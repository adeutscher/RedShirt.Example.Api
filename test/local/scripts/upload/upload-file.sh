#!/usr/bin/env bash
#
# Upload a local file with presigned URLs, the Bash twin of upload-file.py: start it with POST /uploads, PUT each part
# straight to storage, then complete it with POST /uploads/{id}/completions.
#
# Needs curl, jq, sha256sum, and GNU dd.
#
# Environment variables:
#   API_JWT_TOKEN   Bearer access token (required), e.g. export API_JWT_TOKEN="$(./scripts/get-bearer-token.py)"
#   API_BASE_URL    API base URL (default: http://localhost:9000)
#
set -euo pipefail

usage() {
    echo "Usage: $0 [--file-name NAME] [--idempotency-key KEY] [--no-complete] FILE" >&2
    exit 2
}

file_name=""
idempotency_key=""
complete=1
file_path=""
while [ "$#" -gt 0 ]; do
    case "$1" in
        --file-name) file_name="${2:?}"; shift 2 ;;
        --idempotency-key) idempotency_key="${2:?}"; shift 2 ;;
        --no-complete) complete=0; shift ;;
        -h|--help) usage ;;
        -*) usage ;;
        *) file_path="$1"; shift ;;
    esac
done

[ -n "${file_path}" ] || usage
[ -f "${file_path}" ] || { echo "File not found: ${file_path}" >&2; exit 1; }
: "${API_JWT_TOKEN:?Set API_JWT_TOKEN to a bearer access token (see ./scripts/get-bearer-token.py)}"
base_url="${API_BASE_URL:-http://localhost:9000}"
base_url="${base_url%/}"

file_name="${file_name:-$(basename "${file_path}")}"
idempotency_key="${idempotency_key:-$(cat /proc/sys/kernel/random/uuid)}"
size="$(stat -c %s "${file_path}")"
checksum="$(sha256sum "${file_path}" | cut -d ' ' -f 1)"

part_file="$(mktemp)"
trap 'rm -f "${part_file}"' EXIT

# Calls the API with a JSON body (or none), prints the response body, and fails on an HTTP error. Arguments after the
# body are passed on to curl.
api() {
    local method="$1" path="$2" body="${3:-}"
    shift "$(($# < 3 ? $# : 3))"
    local args=(--silent --show-error --fail-with-body -X "${method}"
        -H "Authorization: Bearer ${API_JWT_TOKEN}" -H "Accept: application/json")
    if [ -n "${body}" ]; then
        args+=(-H "Content-Type: application/json" --data "${body}")
    fi
    curl "${args[@]}" "$@" "${base_url}${path}"
}

started="$(api POST /uploads \
    "$(jq -n --arg name "${file_name}" --argjson size "${size}" --arg sum "${checksum}" \
        '{fileName: $name, fileSizeBytes: $size, sha256Checksum: $sum}')" \
    -H "Idempotency-Key: ${idempotency_key}")"

upload_id="$(jq -r '.upload.id' <<< "${started}")"
part_count="$(jq -r '.partCount' <<< "${started}")"
echo "id: ${upload_id} size: ${size} sha256: ${checksum} parts: ${part_count}" \
    "multipart: $(jq -r '.isMultipart' <<< "${started}") idempotency_key: ${idempotency_key}" >&2

# PUTs one slice to its presigned URL. curl sends a file with Content-Length, which storage needs: a piped body would
# go chunked. No API headers: they would break the signature.
put_part() {
    local url="$1" offset="$2" length="$3"
    dd if="${file_path}" of="${part_file}" iflag=skip_bytes,count_bytes skip="${offset}" count="${length}" \
        status=none
    curl --silent --show-error --fail -X PUT -H "Content-Type: application/octet-stream" \
        --upload-file "${part_file}" -o /dev/null "${url}"
}

while read -r part; do
    number="$(jq -r '.partNumber' <<< "${part}")"
    offset="$(jq -r '.offsetBytes' <<< "${part}")"
    length="$(jq -r '.sizeBytes' <<< "${part}")"
    url="$(jq -r '.uploadUrl' <<< "${part}")"
    for attempt in 1 2 3 4; do
        if put_part "${url}" "${offset}" "${length}"; then
            break
        fi
        if [ "${attempt}" -eq 4 ]; then
            echo "part ${number} failed ${attempt} times, giving up" >&2
            exit 1
        fi
        wait_seconds=$((2 ** attempt))
        echo "part ${number} failed, retrying in ${wait_seconds}s with a fresh URL" >&2
        sleep "${wait_seconds}"
        # The URL may have expired: sign this part again.
        url="$(api POST "/uploads/${upload_id}/upload-links" "{\"partNumbers\": [${number}]}" | jq -r '.[0].uploadUrl')"
    done
    echo "sent part ${number}/${part_count} (${length} bytes)" >&2
done < <(jq -c '.parts[]' <<< "${started}")

if [ "${complete}" -eq 0 ]; then
    echo "Parts sent. Complete with: POST /uploads/${upload_id}/completions" >&2
    exit 0
fi

api POST "/uploads/${upload_id}/completions" | jq .
