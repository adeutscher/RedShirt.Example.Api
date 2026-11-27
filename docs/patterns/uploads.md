# Upload Feature Description

This document describes the standards and decisions made around the upload feature in `RedShirt.Example.Api.Upload.*`
and related infrastructure.

The short version is:

* Clients send files straight to file storage through presigned URLs, never through the API.
* Large files go in parts, each with its own presigned URL.
* Uploads are verified before they come to their final resting place, including against the checksum the client
  declared.
* Uploads assume that the file storage back-end can provide presigned URLs for uploads and downloads.
* Uploads use event sourcing to track events.

For information on testing uploads, see the [test/local README](../../test/local/README.md#uploads).

# Configuration

Configuration environment variables for the upload system.

| Setting                                            | Environment variable                      | Default              |
| -------------------------------------------------- | ----------------------------------------- | -------------------- |
| Largest file an upload may declare (nullable)      | `UPLOADS__MAX_UPLOAD_SIZE_BYTES`          | No limit             |
| Unverified bucket                                  | `UPLOADS__BUCKET_UNVERIFIED_ITEMS`        | `unverified-uploads` |
| Verified bucket                                    | `UPLOADS__BUCKET_VERIFIED_ITEMS`          | `verified-uploads`   |
| Presigned download URL lifetime (minutes)          | `UPLOADS__PRESIGNED_URL_LIFETIME_MINUTES` | 15                   |
| Presigned upload URL lifetime (minutes)            | `UPLOADS__UPLOAD_URL_LIFETIME_MINUTES`    | 15                   |
| File size above which uploads go in parts          | `UPLOADS__MULTIPART_THRESHOLD_BYTES`      | 100000000            |
| Size of every part but the last                    | `UPLOADS__MULTIPART_PART_SIZE_BYTES`      | 50000000             |
| Storage address that presigned URLs are signed for | `AWS_S3_PUBLIC_URL`                       | The service URL      |

Every size is in bytes. The part size must be from 5242880 (5 MiB) to 5368709120 (5 GiB), and a file may need at most
10000 parts. These are S3's limits, kept as constants in `UploadOptions`. A file above 5 GiB always goes in parts, since
that is the most one presigned `PUT` takes.

# Decisions

## Internal Endpoints

The current implementation of the upload system exposes several endpoints and parameters intended for internal use.
Though access to these items is restricted, exposing the existence of these endpoints at all to end users is unnecessary
at best and a liability at worst.

A future branch is planned in which the following shall be implemented:

* Mark certain internal endpoints and parameters as internal.
* Maintain separate OpenAPI documents that exclude internal endpoints and parameters.
* Consider separate handling in which trying to access internal endpoints despite not being documented returns an HTTP
  404 rather than an HTTP 403.
    * Security by obscurity is no good, but an extra layer of obscurity over existing security couldn't hurt.

## Presigned Uploads

In order to keep upload traffic off the API process, and to support large files, clients send the bytes of a file
straight to file storage using presigned URLs. The API only ever handles small JSON requests about the upload.

The flow is:

1. **Start**: POST `/uploads` with the file's name, exact size in bytes, and SHA-256 checksum, plus an
   `Idempotency-Key` header. The API records a `Created` event and returns the upload (in the `Uploading` state) with
   one presigned URL per part. A file at or under `UPLOADS__MULTIPART_THRESHOLD_BYTES` has one part, sent by a single
   `PUT`. A larger file is split into parts of `UPLOADS__MULTIPART_PART_SIZE_BYTES`, and the API starts a multipart
   upload in storage for it.
2. **Send**: the client sends each part's slice of the file (`offsetBytes` for `sizeBytes`) by plain `PUT` to its URL.
   The `PUT` carries no API headers, which would break the signature. Parts may go in any order, and at the same time.
3. **Refresh** (when needed): POST `/uploads/{id}/upload-links` with `{"partNumbers": [...]}` signs fresh URLs for
   parts whose URLs expired over a slow connection. An empty list signs every part. Storage keeps parts already sent,
   so a client only resends the ones that failed.
4. **Complete**: POST `/uploads/{id}/completions`. The API checks that storage holds every part at its expected size,
   joins a multipart upload's parts, checks the joined object's size against the declared size, and records a
   `Completed` event. That event starts validation, as before.

Notes:

* Completing is the client's job, not storage's. An upload whose client never completes it stays `Uploading`.
* Completion takes a distributed lock per upload, so two completions at once cannot both record the upload. The loser
  receives a 409.
* Completion is safe to retry. If an earlier attempt joined the parts but failed before recording the event, storage no
  longer knows the multipart upload, and the API checks the joined object instead.
* Deleting or purging an `Uploading` upload aborts its multipart upload and removes anything a single `PUT` left.
* The upload-links and completion endpoints need `upload:write` and are scoped to the upload's owner (or an admin), like
  the other owner-scoped endpoints.
* The multipart upload id stays inside the API, in the `Created` event. Clients only see part URLs.

### Declared Checksums

Since the bytes no longer pass through the API, the API cannot compute the file's checksum as it arrives. Instead the
client declares the SHA-256 checksum when it starts the upload, and the upload's `sha256Checksum` is that declared value.
The validation job hashes the content as it inspects it, in the same pass, and rejects an upload whose content does not
match. So a checksum on an upload is trustworthy once the upload is `Verified` or `Stored`, and is only the client's
claim before then.

S3 can check a checksum on a single `PUT` itself, but not a whole-file SHA-256 across a multipart upload, so the
template checks every upload the same way, in the validation job.

### Storage Neutrality

The storage methods on `IFileStorageService` are named for what they do, not for S3: presigned upload URLs, multipart
uploads, part URLs, part listings, completion, and abort. The same shape exists in other object stores:

| Provider             | Single upload URL      | Upload in parts                                   |
| -------------------- | ---------------------- | ------------------------------------------------- |
| AWS S3, MinIO        | Presigned `PUT`        | Multipart upload with presigned `UploadPart` URLs |
| Azure Blob Storage   | SAS URL for `Put Blob` | SAS URLs for `Put Block`, then `Put Block List`   |
| Google Cloud Storage | Signed URL             | XML API multipart upload with signed part URLs    |

Only `S3FileStorageService` knows it is talking to S3.

### Signing Host

Presigning happens offline, and the signature covers the host. A URL signed with the API's own storage address (for
example `http://ministack:4566` inside the Compose network) does not work for a client outside that network. When
`AWS_S3_PUBLIC_URL` is set, `S3FileStorageService` signs upload and download URLs with a second client for that address
instead. The local Compose stack sets it to `http://localhost:4566`.

### Not Yet Covered

This is a first pass. Known gaps:

* **Abandoned uploads**: nothing yet expires an upload that is never completed. Its multipart upload keeps its parts in
  storage until something aborts it. An S3 lifecycle rule (`AbortIncompleteMultipartUpload`) on the unverified bucket
  covers storage, but the upload record stays `Uploading`. A cleanup job in the style of the background job cleanup
  could expire both.
* **Copies above 5 GB**: the move to the verified bucket uses one `CopyObject` request, which S3 limits to 5 GB. Larger
  files would need a multipart copy.
* **Browsers**: a browser client sending parts to another origin needs a CORS rule on the bucket that allows `PUT` and
  exposes `ETag`. The template's scripts do not need one.
* **A .NET upload helper** for .NET clients is not part of this template.

## Streamed Uploads (Earlier Approach)

Before presigned uploads, the API took the file itself: POST `/uploads` with the bytes as the request body and the file
name in an `X-File-Name` header. The API streamed the body into storage as it arrived, computed the SHA-256 checksum on
the way, and recorded both the `Created` and `Completed` events within the one request. The approach is kept here
because getting it right was finicky, and a project with small files and no direct client access to storage may still
prefer it. `IFileStorageService.UploadAsync` and the `HashingStream` helper that made it work are still in the code.

How it worked:

* **No buffering**: the request body went to `TransferUtility.UploadAsync` through a `HashingStream`, and the SDK
  buffered at most one multipart part (5 MB by default) at a time instead of the whole file.
* **Async reads only**: Kestrel's `Request.Body` refuses synchronous reads by default (`AllowSynchronousIO = false`).
  `PutObjectAsync` reads its input stream synchronously while marshalling the body (see
  [aws-sdk-net#1452](https://github.com/aws/aws-sdk-net/issues/1452) and
  [aws-sdk-net#1534](https://github.com/aws/aws-sdk-net/issues/1534)), which failed against a request body.
  `TransferUtility.UploadAsync` reads non-seekable streams with `ReadAsync`, and `HashingStream` forwarded any
  synchronous read the SDK still made to `ReadAsync` on the request body.
* **Content-Length required**: a request body is not seekable, so the API needed the `Content-Length` header to tell
  the SDK the size up front, and refused requests without it. After the upload, it checked that the bytes read matched
  the declared length.
* **Size limits**: `UPLOADS__MAX_UPLOAD_SIZE_BYTES` also set Kestrel's `MaxRequestBodySize`. In local testing Kestrel
  did not enforce that until significant work had been done, so the service also refused a `Content-Length` over the
  limit before reading anything.
* **Event timing**: the `Created` event was recorded before streaming began, and `Completed` after. A request that
  failed partway left the upload `Uploading` for good. Such uploads cannot be completed by the presigned flow either.

The costs that led to presigned uploads: every byte passed through the API process, a slow client held a request open
for the whole transfer, and a dropped connection meant starting the whole file again.

## Verification

As described above, uploads go directly into storage without immediate verification. Instead, that duty is
delegated to downstream workers. The intent is that items should be verified before any further execution is performed
on them.

In an applied version of this template, it is expected that the back-end worker be notified of upload events through an
implementation of the `IUploadEventBroadcaster` interface (defined in the `RedShirt.Example.Upload.Core` project). The
baseline version of this template performs these duties using mock scripts. This decision was made for the following
reasons:

* The general template does not want to commit to a specific messaging technology.
* Handling of queued messages is more in the domain of
  the [RedShirt.Example.JobWorker Template](https://github.com/adeutscher/RedShirt.Example.JobWorker).

For information on testing uploads, see the [test/local README](../../test/local/README.md#uploads).

## Presigned Download URLs

Large files should not be streamed back through the API on every download. Instead, the GET
`/uploads/{id}/download-link` endpoint returns a time-limited URL that allows the API client to fetch bytes directly
from blob storage.

Presigned URLs are a common capability among object stores:

| Provider             | Notes                                              |
|----------------------|----------------------------------------------------|
| AWS S3               | `GetPreSignedUrl` (used by `S3FileStorageService`) |
| Azure Blob Storage   | Shared access signatures (SAS)                     |
| Google Cloud Storage | Signed URLs                                        |
| MinIO                | S3-compatible presigned URLs                       |

Download links include a `Content-Disposition` header suggesting the original
`fileName` supplied at upload time.

The Compose stack for local testing uses MiniStack with path-style S3 access. Workers and tests should download via the
presigned URL returned by the API rather than adding a dedicated “download bytes” API route.

## Workers

### Direct Blob Storage Access

In a perfect world, the API would completely mask the infrastructure decision of which blob storage technology was in
use. However, some background processes intentionally bypass the API in order keep upload-related endpoint requests
short-lived.

In this template:

* The mock mover worker processes a `Verified` upload by id, copies the object from the unverified bucket to the
  verified bucket **using S3 APIs directly** (see `upload-move-worker.py`), then POSTs to `/uploads/{id}/move-reports`.
  This worker assumes knowledge of the backing storage layout (bucket names are assumed to be known and object keys are
  retrieved from the upload's details as provided by the API).

### Shared Responsibilities

In this template:

* The `upload-validator` user has access to perform duties related to validating uploads within the API.
* The various background worker duties are separated into individual mock worker scripts. In a production deployment,
  these duties could be combined into one worker service, or split across services with queue messages carrying upload
  ids and storage coordinates. The mock Python scripts in `test/local/scripts/upload/` stand in for those workers during
  local testing (see the [test/local README](../../test/local/README.md#uploads) for usage).

The Keycloak **`upload-validator`** realm role is scoped to worker-facing write endpoints:

* POST `/uploads/{id}/verdicts`
* POST `/uploads/{id}/move-reports`

## Upload Owner Scoping

The upload feature uses scoped permissions to ensure that users cannot meddle in the permissions :

* **Search**: non-admin callers only see uploads where `UploadedByUserId`
  matches their JWT `sub`.
* **GET / DELETE / details**: uploader or admin only.
* **Purge** (`DELETE ?purge=true`): needs `upload:purge` (developer and admin) on top of the owner rule above, so
  developers can purge only their own uploads and admins can purge any. Callers without `upload:purge` get 403
  before the upload is looked up, so the response never reveals whether an upload ID exists.
* **Download link** (state-dependent):
    * Non-`Stored`: admin or `upload:validator` (validators fetch content for validation; uploaders cannot download
      until stored).
    * `Stored`: uploader or admin.

Expanding on these permissions such as granting download access to another internal process is an exercise for the
reader.

## Database Tables and Event Sourcing

The upload system uses an event-sourcing style, in part just for an opportunity to practice with the design pattern.

Database Table Details:

* **`UploadEvent`**: append-only JSON events (`Created`, `Completed`, `Validated`, etc).
* **`UploadAggregate`**: this cached projection is updated on each append using an
  `Apply` pattern in the style of the Marten Event Store.

## Platform-agnostic boundaries

| Concern                               | Abstraction                                                                      |
|---------------------------------------|----------------------------------------------------------------------------------|
| Blob I/O                              | `IFileStorageService` (`Common.FileStorage`)                                     |
| S3 implementation                     | `S3FileStorageService` (`Common.Aws.S3FileStorage`)                              |
| Lifecycle signals                     | `IUploadEventBroadcaster` (stub; intended for EventBridge / Event Grid / queues) |
| Validation / move / delete processing | External workers (JobWorker template), not this API                              |

The API hands out presigned URLs so that uploads go straight into storage, records events, and broadcasts state
changes. It does **not**
implement queue consumers: that belongs in
the [JobWorker template](https://github.com/adeutscher/RedShirt.Example.JobWorker).
