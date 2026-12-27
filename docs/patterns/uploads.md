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
|----------------------------------------------------|-------------------------------------------|----------------------|
| Largest file an upload may declare (nullable)      | `UPLOADS__MAX_UPLOAD_SIZE_BYTES`          | No limit             |
| Unverified bucket                                  | `UPLOADS__BUCKET_UNVERIFIED_ITEMS`        | `unverified-uploads` |
| Verified bucket                                    | `UPLOADS__BUCKET_VERIFIED_ITEMS`          | `verified-uploads`   |
| Presigned download URL lifetime (minutes)          | `UPLOADS__PRESIGNED_URL_LIFETIME_MINUTES` | 15                   |
| Presigned upload URL lifetime (minutes)            | `UPLOADS__UPLOAD_URL_LIFETIME_MINUTES`    | 15                   |
| File size above which uploads go in parts          | `UPLOADS__MULTIPART_THRESHOLD_BYTES`      | 100000000            |
| Size of every part but the last                    | `UPLOADS__MULTIPART_PART_SIZE_BYTES`      | 50000000             |
| Storage address that presigned URLs are signed for | `AWS_S3_PUBLIC_URL`                       | The service URL      |
| S3 endpoint, for S3 only (overrides the next row)  | `AWS_S3_SERVICE_URL`                      | `AWS_SERVICE_URL`    |
| Endpoint for every AWS client (unset for AWS)      | `AWS_SERVICE_URL`                         | AWS                  |
| Expire uploads that are never completed            | `UPLOADS__CLEANUP_ENABLED`                | false                |
| Hours after starting before an upload expires      | `UPLOADS__ABANDONED_UPLOAD_EXPIRY_HOURS`  | 24                   |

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
   `Completed` event. That event starts validation (see [Job Flow](#job-flow)).

Notes:

* Completing is the client's job, not storage's. An upload whose client never completes it stays `Uploading` until
  it expires. See [Abandoned Uploads](#abandoned-uploads).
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
client declares the SHA-256 checksum when it starts the upload, and the upload's `sha256Checksum` is that declared
value.
The validation job hashes the content as it inspects it, in the same pass, and rejects an upload whose content does not
match. So a checksum on an upload is trustworthy once the upload is `Verified` or `Stored`, and is only the client's
claim before then.

S3 can check a checksum on a single `PUT` itself, but not a whole-file SHA-256 across a multipart upload, so the
template checks every upload the same way, in the validation job.

### Storage Neutrality

The storage methods on `IFileStorageService` are named for what they do, not for S3: presigned upload URLs, multipart
uploads, part URLs, part listings, completion, and abort. The same shape exists in other object stores:

| Provider             | Single upload URL      | Upload in parts                                   |
|----------------------|------------------------|---------------------------------------------------|
| AWS S3, SeaweedFS    | Presigned `PUT`        | Multipart upload with presigned `UploadPart` URLs |
| Azure Blob Storage   | SAS URL for `Put Blob` | SAS URLs for `Put Block`, then `Put Block List`   |
| Google Cloud Storage | Signed URL             | XML API multipart upload with signed part URLs    |

Only `S3FileStorageService` knows it is talking to S3.

`IFileStorageService` also has helpers that the upload flow does not use yet, for services built on the template:

* `ReadAllBytesAsync` reads a small object into memory. Anything that could be large goes through `OpenReadAsync` or a
  presigned download URL instead.
* `GetPresignedUploadUrlAsync` with a `contentLength` signs the `Content-Length` header into the URL, so the store
  refuses an upload of any other size. Use it when the size is known before the client sends the file.
* `ListMultipartUploadsAsync` lists the multipart uploads still open under a key prefix, oldest first, so that ones
  left behind can be found and aborted. See [Abandoned Uploads](#abandoned-uploads).

### S3 Endpoint

`AWS_SERVICE_URL` points every AWS client (S3, SSM, DynamoDB, IoT) at one endpoint, such as MiniStack. When S3 lives
somewhere else, for example a SeaweedFS store next to a MiniStack that serves the rest, set `AWS_S3_SERVICE_URL` for
S3 alone. Without it, S3 uses `AWS_SERVICE_URL`. Either way, a local endpoint gets path-style addressing
(`ForcePathStyle`), since a bucket name as a subdomain of `localhost` or a Compose service name does not resolve, and
requests are signed for `AWS_REGION` (`us-east-1` when unset).

### Signing Host

Presigning happens offline, and the signature covers the host. A URL signed with the API's own storage address (for
example `http://ministack:4566` inside the Compose network) does not work for a client outside that network. When
`AWS_S3_PUBLIC_URL` is set, `S3FileStorageService` signs upload and download URLs with a second client for that address
instead. The local Compose stack sets it to `http://localhost:4566`.

### Copying Large Files to the Verified Bucket

The move to the verified bucket copies the object inside storage, so the bytes never pass through the worker process.
S3 refuses one `CopyObject` request for a source over 5 GiB, and multipart uploads let files grow past that. So
`S3FileStorageService.CopyAsync` checks the source's size first:

* **Up to 5 GiB**: one `CopyObject` request, as before.
* **Above 5 GiB**: a multipart copy. It starts a multipart upload at the destination, copies byte ranges of the source
  into it with `UploadPartCopy` (`CopyPartAsync` in the .NET SDK), four parts at a time, and completes it. Parts are
  512 MiB, grown as needed so that even a 5 TiB object (S3's largest) needs at most 10000 of them. A failure aborts the
  multipart upload, so no copied parts are left behind.

MiniStack supports `UploadPartCopy`, and an integration test covers the multipart path with a lowered threshold. Callers
of `IFileStorageService.CopyAsync` do not need to know which path ran.

### Abandoned Uploads

A client can start an upload and never complete it: it crashed, lost its connection, or gave up. Until something
removes them, its multipart upload keeps every part sent so far in storage (and keeps costing for it), and the upload
record stays `Uploading`.

With `UPLOADS__CLEANUP_ENABLED=true`, a hosted service in `BackgroundJobs.Cleanup` expires them. Every hour it:

1. Searches for uploads still `Uploading` that started more than `UPLOADS__ABANDONED_UPLOAD_EXPIRY_HOURS` ago.
2. Expires each through the command to expire uploads. That aborts the multipart upload, deletes any object a single
   `PUT`
   left, and records an `Expired` event. The upload moves to the `Expired` state.

Notes:

* The expiry counts from when the upload started, not from the last part sent. Signing fresh part URLs records no
  event, so the API cannot tell a slow upload from an abandoned one. Set the expiry above the time the slowest expected
  upload takes. It must be longer than `UPLOADS__UPLOAD_URL_LIFETIME_MINUTES`, which is checked at startup.
* Expiry takes the same per-upload lock as completion, then reads the upload again. If a completion holds the lock,
  the upload is skipped until the next run. If expiry holds it, the completion receives a 409, and a retry finds the
  upload `Expired`.
* Every API instance with cleanup enabled runs the service. That is safe for the same reason: an upload another
  instance already expired is skipped.
* An expired upload cannot be completed, downloaded, or deleted (there is nothing left to delete). Purging still
  removes its record.
* Uploads left `Uploading` by the earlier streamed approach expire too. They have nothing in storage to remove.

As a backstop, give the unverified bucket a storage lifecycle rule that aborts incomplete multipart uploads after a
few days. It catches multipart uploads the API never recorded, for example when recording the `Created` event failed
and the abort after it failed too. Choose a period longer than `UPLOADS__ABANDONED_UPLOAD_EXPIRY_HOURS`, so the rule
does not remove parts of an upload the API still considers live.

| Provider             | Lifecycle rule                                                                |
|----------------------|-------------------------------------------------------------------------------|
| AWS S3               | `AbortIncompleteMultipartUpload` with `DaysAfterInitiation`                   |
| SeaweedFS            | Check the version's lifecycle support. Without it, expiry is the only cleanup |
| Azure Blob Storage   | Not needed: uncommitted blocks are discarded after seven days                 |
| Google Cloud Storage | `AbortIncompleteMultipartUpload` action with an `age` condition               |

For AWS S3:

```bash
aws s3api put-bucket-lifecycle-configuration \
  --bucket unverified-uploads \
  --lifecycle-configuration '{"Rules": [{"ID": "abort-incomplete-uploads", "Status": "Enabled",
    "Filter": {}, "AbortIncompleteMultipartUpload": {"DaysAfterInitiation": 3}}]}'
```

### Not Yet Covered

This is a first pass. Known gaps:

* **Browsers**: a browser client sending parts straight to storage needs a CORS rule on the unverified bucket. See
  [Browser Clients and CORS](#browser-clients-and-cors). The template's scripts do not need one.
* **A .NET upload helper** for .NET clients is not part of this template.
    * In an applied API, I once had a .NET help library that worked with an interop NuGet published by the API.
      That is not included here for a few different reasons (short answer: there would be too many complications):
        * I legally cannot use the original helper library.
        * Setting that aside, I no longer have access to the helper library.
        * Making this template rely on my own NuGet would go against my own standard for this public template.
        * A helper structured like the original would also need an interop package to rely on.
        * I would need somewhere public-facing to host my own NuGets, and I think that NuGets for uploading to my own
          API standard are a bit too niche to even think about trying to upload to the main NuGet repo. Adding a
          nuget.config pointing at a different repo seems like a bad idea for general trustworthiness.

### Browser Clients and CORS

A browser page on one origin (for example `https://app.example.com`) that sends parts to storage on another origin (the
bucket's address) makes cross-origin requests. The browser first sends a preflight `OPTIONS` request, and only
sends the `PUT` if storage answers with a matching CORS rule. Command-line clients such as the template's scripts skip
all of this, which is why the local stack has no rule.

The rule belongs on the **unverified bucket**, the one that takes uploads. It needs:

* **Allowed origins**: the exact origins of the web front ends that upload. Avoid `*`: the presigned URL is the real
  access control, but a wildcard lets any site use a URL that leaks.
* **Allowed methods**: `PUT` for uploads. Add `GET` and `HEAD` if pages also fetch downloads with `fetch` or
  `XMLHttpRequest`. A plain link or `window.location` to a download URL is a navigation, not a cross-origin request,
  and needs no rule.
* **Allowed headers**: the headers the page sets on the `PUT`, usually just `Content-Type`. A header that is not
  allowed fails the preflight.
* **Exposed headers**: none are needed. The API lists the stored parts itself at completion, so the page never has to
  read the `ETag` that storage returns for each part. Expose `ETag` only if a client tracks parts itself.
* **Max age**: how long the browser may cache the preflight answer, which saves an `OPTIONS` request per part.

The verified bucket needs a rule only for downloads fetched by script, with `GET` and `HEAD` only.

For S3 (and S3-compatible stores such as SeaweedFS and MiniStack), the rule is a CORS configuration on the bucket:

```json
{
  "CORSRules": [
    {
      "AllowedOrigins": ["https://app.example.com"],
      "AllowedMethods": ["PUT"],
      "AllowedHeaders": ["Content-Type"],
      "ExposeHeaders": [],
      "MaxAgeSeconds": 3600
    }
  ]
}
```

```bash
aws s3api put-bucket-cors --bucket unverified-uploads --cors-configuration file://cors.json
```

For local testing, run the same command with `awslocal` (for example from `make-local-aws-resources.sh`) and a local
origin such as `http://localhost:4200`. Other stores have the same settings under other names: CORS rules on the
storage account's Blob service for Azure Blob Storage, and a bucket CORS configuration (`gcloud storage buckets update
--cors-file`) for Google Cloud Storage.

Notes:

* CORS is not access control. It only tells browsers which pages may read responses. Anyone holding a presigned URL can
  still use it outside a browser, so keep URL lifetimes short.
* The page must send each part with no API headers (no `Authorization`, no `Idempotency-Key`). Extra headers both break
  the signature and need allowing in the rule.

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
| SeaweedFS            | S3-compatible presigned URLs                       |

Download links include a `Content-Disposition` header suggesting the original
`fileName` supplied at upload time.

The Compose stack for local testing uses MiniStack with path-style S3 access. An external worker and tests should
download via the presigned URL returned by the API rather than adding a dedicated “download bytes” API route.

## Validation

In this template, upload validation is handled by a background process on the API server.
See [background-events](./background-events.md) for more information on background events' overall structuring.

As described above, uploads go directly into a storage bucket for unverified files without being checked. Instead, that
duty is delegated to background jobs. The intent is that items should be verified before any further execution is
performed on them.

Background work is started by upload events through an implementation of the `IUploadEventBroadcaster` interface
(defined in the `RedShirt.Example.Api.Upload.Core` project). The baseline version of this template turns those events
into background jobs that run inside the API, rather than sending them to an external worker. This decision was made for
the following reasons:

* The general API template does not want to commit to a specific messaging technology.
* Handling of queued messages is more in the domain of
  the [RedShirt.Example.JobWorker Template](https://github.com/adeutscher/RedShirt.Example.JobWorker).

For information on testing uploads, see the [test/local README](../../test/local/README.md#uploads).

### Validation Logic

Since this is only a general template, validation is very simple. An upload is approved when both of these hold:

* The content contains the plaintext word 'potato', in any case. The file is read as UTF-8 text in chunks, so a large
  file is never loaded whole.
* The content's SHA-256 matches the checksum declared when the upload started. The content is hashed in the same pass
  as the word check (see [Declared Checksums](#declared-checksums)).

The actual file-checking logic is located in the `BackgroundJobs.Logic` project, mainly through
`ValidateUploadJobHandler`. The handler leans on a service that is implemented by a CQRS service in the `Core` project.

### Job Flow

1. Completing an upload records a `Completed` event, and `UploadEventBroadcaster` submits a validation job. The upload
   is `NotValidated`.
2. `ValidateUploadJobHandler` inspects and hashes the content, then submits a verdict. The upload's state moves to
   `Verified` or `Rejected`.
3. An approved verdict submits a move job. `MoveUploadJobHandler` copies the object to the verified bucket, reports the
   move, then deletes the original. The upload moves to `Stored`. Files over 5 GiB are copied in parts (see
   [Copying Large Files to the Verified Bucket](#copying-large-files-to-the-verified-bucket)).

Notes:

* Repeating a job is harmless. A validation job for an upload that is no longer waiting for a verdict succeeds without
  doing anything, and each step of a move can be repeated.
* Jobs are submitted after the event is saved, not in the same transaction. If submission fails, the upload stays
  `NotValidated` or `Verified`. A verdict or move report can still be posted by hand through POST
  `/uploads/{id}/verdicts` or POST `/uploads/{id}/move-reports`.

### Migration to JobWorker

If you wish to move your applied API's background events handling to an external worker like an
applied [JobWorker template](https://github.com/adeutscher/RedShirt.Example.JobWorker), then you will need to:

* Change the API's `BackgroundJobSubmitter` to send jobs to the JobWorker's queue.
  See [Migration Actions](./background-events.md#migration-actions) for the general steps.
* Call the API's existing endpoints in place of the CQRS handlers the template uses now:
    * Validation (`IUploadValidationService`):
        * GET `/uploads/{id}` for the upload's state and declared SHA-256 checksum.
        * GET `/uploads/{id}/download-link` for a presigned URL to read the content.
        * POST `/uploads/{id}/verdicts` to approve or reject the upload.
    * Moving to the verified bucket (`MoveUploadJobHandler`):
        * GET `/uploads/{id}` for the upload's state.
        * GET `/uploads/{id}/details/internal` for the object key.
        * Storage APIs for the copy and delete, which go to storage directly rather than through the API.
        * POST `/uploads/{id}/move-reports` to report the move. Copy, report, then delete, so every step can be
          repeated.
* In the JobWorker, implement `IUploadValidationService` and the move job's `IUploadStorageService` with a connector
  to those endpoints.
* Give the JobWorker a system user with the `upload-validator` role, which can call all of the endpoints above.
  It is the only non-admin role that can post verdicts and move reports, or get a download link before an upload is
  `Stored`. The local Keycloak realm already has one (`test/local/keycloak/realm-example.json`), and
  `get-bearer-token.py --upload-validator` fetches a token for it. An applied project creates its own in its identity
  provider.
* Pivot to using presigned URLs to download the pending file, as a user would.

Some other things that might be worth considering:

* The server could, in theory, host a secondary API on another port for internal use and not publicly expose internal
  upload judgment endpoints at all. I haven't explored that concept at all within this template.
* I have pondered the concept of having a second `swagger.json` for internal use, but have not explored the concept
  further within this template.

## Upload Owner Scoping

The upload feature uses scoped permissions to ensure that users cannot meddle with each other's uploads. "Admin" below
means a caller with the `api:unrestricted` permission (the `admin` role).

* **Search**: non-admin callers only see uploads where `UploadedByUserId` matches their JWT `sub`.
* **Completions and upload links**: uploader or admin only.
* **GET**: uploader, admin, or `upload-validator`.
* **Details**: uploader or admin only.
* **Internal details**: admin or `upload-validator` only.
* **DELETE**: uploader or admin. An `upload-validator` caller can also delete, but only uploads in the `Rejected`
  state.
* **Purge** (`DELETE ?purge=true`): needs `upload:purge` (developer and admin) on top of the owner rule above, so
  developers can purge only their own uploads and admins can purge any. Callers without `upload:purge` get 403
  before the upload is looked up, so the response never reveals whether an upload ID exists.
* **Download link** (state-dependent):
    * Non-`Stored`: admin or `upload-validator` (validators fetch content for validation, and uploaders cannot download
      until stored).
    * `Stored`: uploader, admin, or `upload-validator`.

A caller who fails an owner check gets 404 rather than 403, so the response does not reveal that the upload exists.

Expanding on these permissions, such as granting download access to another internal process, is an exercise for the
reader.

## Database Tables and Event Sourcing

The upload system uses an event-sourcing style, in part just for an opportunity to practice with the design pattern.

Database Table Details:

* **`UploadEvent`**: append-only JSON events (`Created`, `Completed`, `Validated`, etc).
* **`UploadAggregate`**: this cached projection is updated on each append using an
  `Apply` pattern in the style of the Marten Event Store.

## Platform-agnostic boundaries

| Concern                        | Abstraction                                                                                                     |
|--------------------------------|-----------------------------------------------------------------------------------------------------------------|
| Blob I/O                       | `IFileStorageService` (`Common.FileStorage`)                                                                    |
| S3 implementation              | `S3FileStorageService` (`Common.Aws.S3FileStorage`)                                                             |
| Lifecycle signals              | `IUploadEventBroadcaster` (submits background jobs, could also publish to EventBridge or Event Grid)            |
| Job submission                 | `IBackgroundJobSubmitter` (the API's BackgroundJob table, or a JobWorker queue after migration)                 |
| Validation and move processing | `IUploadValidationService` and `IUploadStorageService` (CQRS handlers in the API, API connector in a JobWorker) |

The API hands out presigned URLs so that uploads go straight into storage, records events, and broadcasts state
changes. In this template it also runs the validation and move jobs itself, from its BackgroundJob table. It does
**not** implement queue consumers: once the jobs are moved to a queue (see [Migration to JobWorker](#migration-to-jobworker)),
consuming them belongs in the [JobWorker template](https://github.com/adeutscher/RedShirt.Example.JobWorker).
