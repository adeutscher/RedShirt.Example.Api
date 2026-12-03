using Microsoft.Extensions.Options;
using RedShirt.Example.Api.Common.Distributed.Services.Abstractions;
using RedShirt.Example.Api.Common.Exceptions.Responses;
using RedShirt.Example.Api.Common.FileStorage.Services;
using RedShirt.Example.Api.Upload.Core.Configuration;
using RedShirt.Example.Api.Upload.Core.Events;
using RedShirt.Example.Api.Upload.Core.Models;
using RedShirt.Example.Api.Upload.Core.Models.Requests;
using RedShirt.Example.Api.Upload.Core.Models.Responses;
using RedShirt.Example.Api.Upload.Core.Services;
using RedShirt.Example.Api.Upload.Core.Validation;
using RedShirt.Example.Api.Upload.Implementation.Aggregates;
using RedShirt.Example.Api.Upload.Implementation.Repositories;

namespace RedShirt.Example.Api.Upload.Implementation.Services;

internal sealed class UploadService(
    IUploadRepository repository,
    IFileStorageService fileStorageService,
    IUploadEventBroadcaster eventBroadcaster,
    IAbstractedLockService lockService,
    IOptions<UploadOptions> uploadOptions) : IUploadService
{
    /// <summary>
    ///     Held while an upload is completed or expired, so the two cannot interleave.
    /// </summary>
    internal static string CompletionLockKey(Guid uploadId)
    {
        return $"upload-completion:{uploadId:N}";
    }

    private static string BuildObjectKey(Guid uploadId, string uploadedByUserId)
    {
        return $"{uploadedByUserId}/{uploadId:N}";
    }

    private async Task<UploadAggregate> GetDownloadableAggregateAsync(Guid id, CancellationToken cancellationToken)
    {
        var aggregate = await repository.GetAggregateFromEventsAsync(id, cancellationToken);
        if (aggregate.Id == Guid.Empty)
        {
            throw new ResourceNotFoundException();
        }

        if (aggregate.State is UploadState.Uploading or UploadState.Deleted or UploadState.Expired)
        {
            throw new BadRequestException("Upload is not available for download.");
        }

        return aggregate;
    }

    private string ResolveBucket(UploadAggregate aggregate)
    {
        var options = uploadOptions.Value;
        return aggregate.UsesVerifiedBucket()
            ? options.BucketVerifiedItems
            : options.BucketUnverifiedItems;
    }

    public async Task<UploadStartModel> CreateAsync(UploadServiceCreateRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.FileName))
        {
            throw new BadRequestException("File name cannot be empty.");
        }

        if (!PosixFileName.IsValid(request.FileName))
        {
            throw new BadRequestException(PosixFileName.InvalidMessage);
        }

        if (string.IsNullOrWhiteSpace(request.UploadedByUserId))
        {
            throw new BadRequestException("Uploading user id cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            throw new BadRequestException("Idempotency key cannot be empty.");
        }

        if (request.FileSizeBytes <= 0)
        {
            throw new BadRequestException("File size must be more than 0 bytes.");
        }

        if (!Sha256ChecksumMethods.IsValid(request.Sha256Checksum))
        {
            throw new BadRequestException(Sha256ChecksumMethods.InvalidMessage);
        }

        var options = uploadOptions.Value;
        if (options.MaxUploadSizeBytes is > 0 && request.FileSizeBytes > options.MaxUploadSizeBytes)
        {
            throw new RequestTooLargeException(
                $"Upload exceeds the maximum allowed size of {options.MaxUploadSizeBytes.Value} bytes.");
        }

        var (isMultipart, partSize, partCount) = PlanParts(request.FileSizeBytes, options);

        if (await repository.ExistsByIdempotencyKeyAsync(request.IdempotencyKey, cancellationToken))
        {
            throw new ConflictException("An upload with this idempotency key already exists.");
        }

        var uploadId = Guid.NewGuid();
        var objectKey = BuildObjectKey(uploadId, request.UploadedByUserId);
        var multipartUploadId = isMultipart
            ? await fileStorageService.StartMultipartUploadAsync(options.BucketUnverifiedItems, objectKey,
                cancellationToken)
            : null;

        var createdEvent = new UploadCreatedEvent
        {
            UploadId = uploadId,
            UploadedByUserId = request.UploadedByUserId,
            UploadedByUsername = request.UploadedByUsername,
            UploaderIpAddress = request.UploaderIpAddress,
            FileName = request.FileName,
            IdempotencyKey = request.IdempotencyKey,
            DeclaredFileSizeBytes = request.FileSizeBytes,
            DeclaredSha256Checksum = request.Sha256Checksum.ToLowerInvariant(),
            StorageObjectKey = objectKey,
            MultipartUploadId = multipartUploadId,
            PartSizeBytes = partSize,
            PartCount = partCount
        };

        UploadSummaryModel summary;
        try
        {
            summary = await repository.AppendEventAsync(uploadId, UploadEventType.Created, createdEvent,
                cancellationToken);
        }
        catch
        {
            if (multipartUploadId is not null)
            {
                // Nothing refers to the multipart upload yet, so it would only collect parts nobody can complete.
                await fileStorageService.AbortMultipartUploadAsync(options.BucketUnverifiedItems, objectKey,
                    multipartUploadId, CancellationToken.None);
            }

            throw;
        }

        await eventBroadcaster.BroadcastUploadCreatedAsync(createdEvent, summary, cancellationToken);

        var aggregate = await repository.GetAggregateFromEventsAsync(uploadId, cancellationToken);
        return new UploadStartModel
        {
            Upload = summary,
            IsMultipart = isMultipart,
            PartSizeBytes = partSize,
            PartCount = partCount,
            Parts = await SignPartsAsync(aggregate, Enumerable.Range(1, partCount).ToList(), cancellationToken)
        };
    }

    /// <summary>
    ///     Decides how a file of <paramref name="fileSizeBytes" /> is sent: in one <c>PUT</c> up to the threshold, and in
    ///     parts above it.
    /// </summary>
    internal static (bool IsMultipart, long PartSizeBytes, int PartCount) PlanParts(long fileSizeBytes,
        UploadOptions options)
    {
        var isMultipart = fileSizeBytes > options.MultipartThresholdBytes
                          || fileSizeBytes > UploadOptions.MaxSingleUploadSizeBytes;
        if (!isMultipart)
        {
            return (false, fileSizeBytes, 1);
        }

        var partSize = options.MultipartPartSizeBytes;
        if (partSize is < UploadOptions.MinPartSizeBytes or > UploadOptions.MaxPartSizeBytes)
        {
            // A configuration mistake, not the client's.
            throw new InvalidOperationException(
                $"Multipart part size {partSize} is outside {UploadOptions.MinPartSizeBytes} to " +
                $"{UploadOptions.MaxPartSizeBytes} bytes.");
        }

        var partCount = (fileSizeBytes + partSize - 1) / partSize;
        if (partCount > UploadOptions.MaxParts)
        {
            throw new BadRequestException(
                $"At parts of {partSize} bytes, the file would need {partCount} parts. " +
                $"At most {UploadOptions.MaxParts} are allowed.");
        }

        return (true, partSize, (int) partCount);
    }

    private async Task<IReadOnlyList<UploadPartLinkModel>> SignPartsAsync(UploadAggregate aggregate,
        IReadOnlyList<int> partNumbers, CancellationToken cancellationToken)
    {
        var options = uploadOptions.Value;
        var validity = TimeSpan.FromMinutes(options.UploadUrlLifetimeMinutes);
        var expiresAtUtc = DateTime.UtcNow.Add(validity);
        var objectKey = aggregate.PendingStorageObjectKey!;
        var links = new List<UploadPartLinkModel>(partNumbers.Count);
        foreach (var partNumber in partNumbers)
        {
            var url = aggregate.MultipartUploadId is { } multipartUploadId
                ? await fileStorageService.GetPresignedPartUploadUrlAsync(options.BucketUnverifiedItems, objectKey,
                    multipartUploadId, partNumber, validity, cancellationToken)
                : await fileStorageService.GetPresignedUploadUrlAsync(options.BucketUnverifiedItems, objectKey,
                    validity, cancellationToken);
            links.Add(new UploadPartLinkModel
            {
                PartNumber = partNumber,
                OffsetBytes = aggregate.PartOffsetBytes(partNumber),
                SizeBytes = aggregate.ExpectedPartSizeBytes(partNumber),
                UploadUrl = url,
                ExpiresAtUtc = expiresAtUtc
            });
        }

        return links;
    }

    private async Task<UploadAggregate> GetClientUploadAsync(Guid id, CancellationToken cancellationToken)
    {
        var aggregate = await repository.GetAggregateFromEventsAsync(id, cancellationToken);
        if (aggregate.Id == Guid.Empty)
        {
            throw new ResourceNotFoundException();
        }

        if (aggregate.State != UploadState.Uploading)
        {
            throw new ConflictException($"Upload is {aggregate.State}, not waiting for its file.");
        }

        if (!aggregate.CanBeCompletedByClient)
        {
            // An upload streamed through the API before presigned uploads, left Uploading by a failed request.
            throw new ConflictException("Upload was not started with presigned URLs, and cannot be completed.");
        }

        return aggregate;
    }

    public async Task<IReadOnlyList<UploadPartLinkModel>> GetUploadLinksAsync(
        UploadServiceUploadLinksRequest request, CancellationToken cancellationToken = default)
    {
        var aggregate = await GetClientUploadAsync(request.UploadId, cancellationToken);
        var partCount = aggregate.PartCount!.Value;
        if (request.PartNumbers.Any(p => p < 1 || p > partCount))
        {
            throw new BadRequestException($"Parts are numbered 1 to {partCount}.");
        }

        var partNumbers = request.PartNumbers.Count == 0
            ? Enumerable.Range(1, partCount).ToList()
            : request.PartNumbers.Distinct().Order().ToList();
        return await SignPartsAsync(aggregate, partNumbers, cancellationToken);
    }

    public async Task<UploadSummaryModel> CompleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        // Two completions at once would both find every part and both record the upload as completed.
        var heldLock = await lockService.GetLockAsync(CompletionLockKey(id), cancellationToken);
        if (!heldLock.IsAcquired)
        {
            throw new ConflictException("Upload is already being completed. Try again in a moment.");
        }

        try
        {
            var aggregate = await GetClientUploadAsync(id, cancellationToken);
            var options = uploadOptions.Value;
            var bucket = options.BucketUnverifiedItems;
            var objectKey = aggregate.PendingStorageObjectKey!;
            var declaredSize = aggregate.DeclaredFileSizeBytes!.Value;

            var parts = aggregate.MultipartUploadId is { } multipartUploadId
                ? await fileStorageService.ListPartsAsync(bucket, objectKey, multipartUploadId, cancellationToken)
                : null;
            if (parts is not null)
            {
                var partCount = aggregate.PartCount!.Value;
                var wrongParts = Enumerable.Range(1, partCount)
                    .Where(n => parts.FirstOrDefault(p => p.PartNumber == n)?.SizeBytes
                                != aggregate.ExpectedPartSizeBytes(n))
                    .ToList();
                if (wrongParts.Count > 0)
                {
                    throw new ConflictException(
                        $"Parts not yet uploaded at their expected size: {string.Join(", ", wrongParts)}.");
                }

                await fileStorageService.CompleteMultipartUploadAsync(bucket, objectKey, aggregate.MultipartUploadId!,
                    parts.Where(p => p.PartNumber <= partCount).ToList(), cancellationToken);
            }

            /*
             * Also reached for a multipart upload that storage no longer knows: a completion that joined the parts but
             * failed before recording the event. The joined object is checked like a single PUT.
             */
            var storedSize = await fileStorageService.GetObjectSizeAsync(bucket, objectKey, cancellationToken);
            if (storedSize is null)
            {
                throw new ConflictException("No file has been uploaded yet.");
            }

            if (storedSize != declaredSize)
            {
                throw new ConflictException(
                    $"The uploaded file is {storedSize} bytes, but the upload declared {declaredSize} bytes.");
            }

            var completedEvent = new UploadCompletedEvent
            {
                UploadId = id,
                StorageObjectKey = objectKey,
                // Declared by the client, and checked against the content by the validation job.
                Sha256Checksum = aggregate.DeclaredSha256Checksum!,
                FileSizeBytes = declaredSize
            };

            var summary = await repository.AppendEventAsync(id, UploadEventType.Completed, completedEvent,
                cancellationToken);
            await eventBroadcaster.BroadcastUploadCompletedAsync(completedEvent, summary, cancellationToken);
            return summary;
        }
        finally
        {
            await heldLock.UnlockAsync(CancellationToken.None);
        }
    }

    public async Task<UploadSummaryModel> ExpireAsync(Guid id, DateTime createdBeforeUtc,
        CancellationToken cancellationToken = default)
    {
        // A completion that is joining the parts right now must not have them aborted underneath it.
        var heldLock = await lockService.GetLockAsync(CompletionLockKey(id), cancellationToken);
        if (!heldLock.IsAcquired)
        {
            throw new ConflictException("Upload is being completed.");
        }

        try
        {
            // Read after taking the lock, so a completion that just finished is seen.
            var aggregate = await repository.GetAggregateFromEventsAsync(id, cancellationToken);
            if (aggregate.Id == Guid.Empty)
            {
                throw new ResourceNotFoundException();
            }

            if (aggregate.State != UploadState.Uploading)
            {
                throw new ConflictException($"Upload is {aggregate.State}, not waiting for its file.");
            }

            if (aggregate.DateCreatedUtc >= createdBeforeUtc)
            {
                throw new ConflictException("Upload is not old enough to expire.");
            }

            await RemoveIncompleteUploadAsync(aggregate, cancellationToken);

            var expiredEvent = new UploadExpiredEvent {UploadId = id};
            var summary = await repository.AppendEventAsync(id, UploadEventType.Expired, expiredEvent,
                cancellationToken);
            await eventBroadcaster.BroadcastUploadExpiredAsync(expiredEvent, summary, cancellationToken);
            return summary;
        }
        finally
        {
            await heldLock.UnlockAsync(CancellationToken.None);
        }
    }

    /// <summary>
    ///     Removes what storage holds for an upload that never completed: the open multipart upload, if any, and the
    ///     object a single PUT may have left.
    /// </summary>
    private async Task RemoveIncompleteUploadAsync(UploadAggregate aggregate, CancellationToken cancellationToken)
    {
        if (aggregate.State != UploadState.Uploading || string.IsNullOrWhiteSpace(aggregate.PendingStorageObjectKey))
        {
            return;
        }

        var bucket = uploadOptions.Value.BucketUnverifiedItems;
        if (aggregate.MultipartUploadId is { } multipartUploadId)
        {
            await fileStorageService.AbortMultipartUploadAsync(bucket, aggregate.PendingStorageObjectKey,
                multipartUploadId, cancellationToken);
        }

        await fileStorageService.DeleteAsync(bucket, aggregate.PendingStorageObjectKey, cancellationToken);
    }

    public async Task<UploadSummaryModel> GetSummaryAsync(Guid id, CancellationToken cancellationToken = default)
    {
        // ReSharper disable once ConvertIfStatementToReturnStatement
        if (await repository.GetSummaryAsync(id, cancellationToken) is not { } summary)
        {
            throw new ResourceNotFoundException();
        }

        return summary;
    }

    public async Task<UploadDetailsInternalModel> GetDetailsAsync(Guid id,
        CancellationToken cancellationToken = default)
    {
        var aggregate = await repository.GetAggregateFromEventsAsync(id, cancellationToken);
        // ReSharper disable once ConvertIfStatementToReturnStatement
        if (aggregate.Id == Guid.Empty)
        {
            throw new ResourceNotFoundException();
        }

        return aggregate.ToInternalDetailsModel();
    }

    public Task<UploadSearchResponse> SearchAsync(UploadServiceSearchRequest parameters, Guid? continuationToken,
        CancellationToken cancellationToken = default)
    {
        return repository.SearchAsync(parameters, continuationToken, cancellationToken);
    }

    public async Task<UploadSummaryModel> SubmitVerdictAsync(UploadServiceVerdictRequest request,
        CancellationToken cancellationToken = default)
    {
        var aggregate = await repository.GetAggregateFromEventsAsync(request.UploadId, cancellationToken);
        if (aggregate.Id == Guid.Empty)
        {
            throw new ResourceNotFoundException();
        }

        if (aggregate.State != UploadState.NotValidated)
        {
            throw new BadRequestException("Upload is not awaiting validation.");
        }

        if (request.Approved)
        {
            var validatedEvent = new UploadValidatedEvent {UploadId = request.UploadId};
            var summary = await repository.AppendEventAsync(request.UploadId, UploadEventType.Validated,
                validatedEvent,
                cancellationToken);
            await eventBroadcaster.BroadcastUploadValidatedAsync(validatedEvent, summary, cancellationToken);
            return summary;
        }

        var rejectedEvent = new UploadRejectedEvent {UploadId = request.UploadId};
        var rejectedSummary = await repository.AppendEventAsync(request.UploadId, UploadEventType.Rejected,
            rejectedEvent, cancellationToken);
        await eventBroadcaster.BroadcastUploadRejectedAsync(rejectedEvent, rejectedSummary, cancellationToken);
        return rejectedSummary;
    }

    public async Task<string> CopyToVerifiedStorageAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var aggregate = await repository.GetAggregateFromEventsAsync(id, cancellationToken);
        if (aggregate.Id == Guid.Empty)
        {
            throw new ResourceNotFoundException();
        }

        if (aggregate.State != UploadState.Verified)
        {
            throw new BadRequestException("Upload is not awaiting a move.");
        }

        // The verified copy keeps the same object key, as the mock mover script did.
        var options = uploadOptions.Value;
        var objectKey = aggregate.StorageObjectKey;
        await fileStorageService.CopyAsync(options.BucketUnverifiedItems, objectKey, options.BucketVerifiedItems,
            objectKey, cancellationToken);
        return objectKey;
    }

    public async Task RemoveUnverifiedCopyAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var aggregate = await repository.GetAggregateFromEventsAsync(id, cancellationToken);
        if (aggregate.Id == Guid.Empty)
        {
            throw new ResourceNotFoundException();
        }

        if (aggregate.State != UploadState.Stored)
        {
            throw new BadRequestException("Upload is not stored.");
        }

        var options = uploadOptions.Value;
        if (string.IsNullOrWhiteSpace(aggregate.StorageObjectKey)
            || (string.Equals(options.BucketUnverifiedItems, options.BucketVerifiedItems, StringComparison.Ordinal)
                && string.Equals(aggregate.StorageObjectKey, aggregate.VerifiedStorageObjectKey,
                    StringComparison.Ordinal)))
        {
            // Nothing separate to remove. With one bucket for both, this would delete the stored file itself.
            return;
        }

        await fileStorageService.DeleteAsync(options.BucketUnverifiedItems, aggregate.StorageObjectKey,
            cancellationToken);
    }

    public async Task<UploadSummaryModel> SubmitMoveReportAsync(UploadServiceMoveReportRequest request,
        CancellationToken cancellationToken = default)
    {
        var aggregate = await repository.GetAggregateFromEventsAsync(request.UploadId, cancellationToken);
        if (aggregate.Id == Guid.Empty)
        {
            throw new ResourceNotFoundException();
        }

        if (aggregate.State != UploadState.Verified)
        {
            throw new BadRequestException("Upload is not awaiting a move report.");
        }

        if (string.IsNullOrWhiteSpace(request.VerifiedStorageObjectKey))
        {
            throw new BadRequestException("Verified storage object key cannot be empty.");
        }

        var storedEvent = new UploadStoredEvent
        {
            UploadId = request.UploadId,
            VerifiedStorageObjectKey = request.VerifiedStorageObjectKey
        };

        var summary = await repository.AppendEventAsync(request.UploadId, UploadEventType.Stored, storedEvent,
            cancellationToken);
        await eventBroadcaster.BroadcastUploadStoredAsync(storedEvent, summary, cancellationToken);
        return summary;
    }

    public async Task<UploadSummaryModel> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var aggregate = await repository.GetAggregateFromEventsAsync(id, cancellationToken);
        if (aggregate.Id == Guid.Empty)
        {
            throw new ResourceNotFoundException();
        }

        if (aggregate.State == UploadState.Deleted)
        {
            throw new BadRequestException("Upload is already deleted.");
        }

        if (aggregate.State == UploadState.Expired)
        {
            // Expiry already removed its file. Purge removes the record.
            throw new BadRequestException("Upload has expired.");
        }

        var options = uploadOptions.Value;
        var bucket = aggregate.UsesVerifiedBucket()
            ? options.BucketVerifiedItems
            : options.BucketUnverifiedItems;
        var objectKey = aggregate.ResolveDownloadObjectKey();

        if (!string.IsNullOrWhiteSpace(objectKey))
        {
            await fileStorageService.DeleteAsync(bucket, objectKey, cancellationToken);
        }

        await RemoveIncompleteUploadAsync(aggregate, cancellationToken);

        var deletedEvent = new UploadDeletedEvent {UploadId = id};
        var summary = await repository.AppendEventAsync(id, UploadEventType.Deleted, deletedEvent,
            cancellationToken);
        await eventBroadcaster.BroadcastUploadDeletedAsync(deletedEvent, summary, cancellationToken);
        return summary;
    }

    public async Task PurgeAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var aggregate = await repository.GetAggregateFromEventsAsync(id, cancellationToken);
        if (aggregate.Id == Guid.Empty)
        {
            throw new ResourceNotFoundException();
        }

        var options = uploadOptions.Value;
        if (!string.IsNullOrWhiteSpace(aggregate.StorageObjectKey))
        {
            await fileStorageService.DeleteAsync(options.BucketUnverifiedItems, aggregate.StorageObjectKey,
                cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(aggregate.VerifiedStorageObjectKey))
        {
            await fileStorageService.DeleteAsync(options.BucketVerifiedItems, aggregate.VerifiedStorageObjectKey,
                cancellationToken);
        }

        await RemoveIncompleteUploadAsync(aggregate, cancellationToken);

        await repository.PurgeAsync(id, cancellationToken);

        var purgedEvent = new UploadPurgedEvent {UploadId = id};
        await eventBroadcaster.BroadcastUploadPurgedAsync(purgedEvent, cancellationToken);
    }

    public async Task<Stream> OpenContentAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var aggregate = await GetDownloadableAggregateAsync(id, cancellationToken);
        return await fileStorageService.OpenReadAsync(ResolveBucket(aggregate), aggregate.ResolveDownloadObjectKey(),
            cancellationToken);
    }

    public async Task<UploadDownloadLinkModel> GetDownloadLinkAsync(Guid id,
        CancellationToken cancellationToken = default)
    {
        var aggregate = await GetDownloadableAggregateAsync(id, cancellationToken);

        var options = uploadOptions.Value;
        var bucket = ResolveBucket(aggregate);
        var objectKey = aggregate.ResolveDownloadObjectKey();
        var validity = TimeSpan.FromMinutes(options.PresignedUrlLifetimeMinutes);
        var url = await fileStorageService.GetPresignedDownloadUrlAsync(bucket, objectKey, validity,
            aggregate.FileName, cancellationToken);

        return new UploadDownloadLinkModel
        {
            DownloadUrl = url,
            ExpiresAtUtc = DateTime.UtcNow.Add(validity)
        };
    }
}