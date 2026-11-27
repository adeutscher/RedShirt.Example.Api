#!/usr/bin/env python3
"""Upload a local file with presigned URLs: start it, PUT each part to storage, then complete it."""

from __future__ import annotations

import hashlib
import json
import os
import sys
import time
import urllib.error
import urllib.request
import uuid

from upload_script_common import api_request, create_parser, get_api_base_url, require_api_jwt_token

# A failed part is tried this many times, with a growing wait, before the upload stops.
PART_TRIES = 4


def sha256_of(path: str) -> str:
    digest = hashlib.sha256()
    with open(path, "rb") as file:
        for chunk in iter(lambda: file.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def put_part(path: str, part: dict) -> None:
    """PUTs one slice of the file to its presigned URL. No API headers: they would break the signature."""
    with open(path, "rb") as file:
        file.seek(part["offsetBytes"])
        body = file.read(part["sizeBytes"])
    request = urllib.request.Request(
        part["uploadUrl"],
        data=body,
        method="PUT",
        headers={"Content-Type": "application/octet-stream"},
    )
    with urllib.request.urlopen(request, timeout=300) as response:
        response.read()


def send_part(base_url: str, token: str, upload_id: str, path: str, part: dict) -> None:
    for attempt in range(1, PART_TRIES + 1):
        try:
            put_part(path, part)
            return
        except (urllib.error.HTTPError, urllib.error.URLError, TimeoutError) as error:
            if attempt >= PART_TRIES:
                raise
            wait = 2**attempt
            print(
                f"part {part['partNumber']} failed ({error}), retrying in {wait}s with a fresh URL",
                file=sys.stderr,
            )
            time.sleep(wait)
            # The URL may have expired while waiting, or while earlier parts were sent: sign this part again.
            fresh = api_request(
                base_url,
                token,
                "POST",
                f"/uploads/{upload_id}/upload-links",
                {"partNumbers": [part["partNumber"]]},
            )
            part = fresh[0]


def main() -> int:
    parser = create_parser(
        "Upload a local file: POST /uploads, PUT each part to its presigned URL, "
        "then POST /uploads/{id}/completions"
    )
    parser.add_argument("file", help="Path to the file to upload")
    parser.add_argument(
        "--file-name",
        help="File name to record (default: basename of the file path)",
    )
    parser.add_argument(
        "--idempotency-key",
        help="Idempotency-Key header value (default: random UUID)",
    )
    parser.add_argument(
        "--no-complete",
        action="store_true",
        help="Send the parts but leave the upload in Uploading, to try completing it by hand",
    )
    args = parser.parse_args()

    token = require_api_jwt_token()
    base_url = get_api_base_url()
    file_path = args.file
    if not os.path.isfile(file_path):
        raise SystemExit(f"File not found: {file_path}")

    file_name = args.file_name or os.path.basename(file_path)
    idempotency_key = args.idempotency_key or str(uuid.uuid4())
    size = os.path.getsize(file_path)
    checksum = sha256_of(file_path)

    start_request = urllib.request.Request(
        f"{base_url.rstrip('/')}/uploads",
        data=json.dumps({"fileName": file_name, "fileSizeBytes": size, "sha256Checksum": checksum}).encode(
            "utf-8"
        ),
        method="POST",
        headers={
            "Authorization": f"Bearer {token}",
            "Accept": "application/json",
            "Content-Type": "application/json",
            "Idempotency-Key": idempotency_key,
        },
    )
    try:
        with urllib.request.urlopen(start_request, timeout=120) as response:
            started = json.loads(response.read().decode("utf-8"))
    except urllib.error.HTTPError as error:
        body = error.read().decode("utf-8", errors="replace")
        print(f"HTTP {error.code}: {body}", file=sys.stderr)
        return 1

    upload_id = started["upload"]["id"]
    parts = started["parts"]
    print(
        f"id: {upload_id} size: {size} sha256: {checksum} parts: {len(parts)} "
        f"multipart: {started['isMultipart']} idempotency_key: {idempotency_key}",
        file=sys.stderr,
    )

    for part in parts:
        send_part(base_url, token, upload_id, file_path, part)
        print(f"sent part {part['partNumber']}/{len(parts)} ({part['sizeBytes']} bytes)", file=sys.stderr)

    if args.no_complete:
        print(f"Parts sent. Complete with: POST /uploads/{upload_id}/completions", file=sys.stderr)
        return 0

    summary = api_request(base_url, token, "POST", f"/uploads/{upload_id}/completions")
    print(json.dumps(summary, indent=2))
    print(f"id: {summary.get('id')} state: {summary.get('state')} idempotency_key: {idempotency_key}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
