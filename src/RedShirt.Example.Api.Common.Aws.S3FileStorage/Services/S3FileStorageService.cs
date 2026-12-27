using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Transfer;
using RedShirt.Example.Api.Common.Aws.S3FileStorage.Helpers;
using RedShirt.Example.Api.Common.FileStorage.Services;
using System.Net;

namespace RedShirt.Example.Api.Common.Aws.S3FileStorage.Services;

/// <param name="s3">The client the service talks to.</param>
/// <param name="presigner">The client that signs URLs for API clients. See <see cref="S3PresigningClient" />.</param>
internal sealed class S3FileStorageService(IAmazonS3 s3, S3PresigningClient presigner)
    : IFileStorageService, IDisposable
{
    /// <summary>
    ///     The largest object one <c>CopyObject</c> request copies. S3 refuses a larger source outright.
    /// </summary>
    internal const long MaxSingleCopySizeBytes = 5_368_709_120;

    /// <summary>The most parts in one multipart upload.</summary>
    private const int MaxParts = 10_000;

    /// <summary>The smallest part, except the last.</summary>
    private const long MinPartSizeBytes = 5_242_880;

    /// <summary>Parts copied at once. Each is a request that S3 serves on its side, so a few at once is enough.</summary>
    private const int ConcurrentPartCopies = 4;

    private readonly TransferUtility _transferUtility = new(s3);

    private static long ResolveContentLength(Stream content, long? contentLength)
    {
        if (contentLength is >= 0)
        {
            return contentLength.Value;
        }

        if (content.CanSeek)
        {
            return content.Length;
        }

        throw new ArgumentException(
            "Content length must be provided when the stream is not seekable.",
            nameof(contentLength));
    }

    /// <summary>
    ///     Copies an object above the single-copy limit inside S3: start a multipart upload at the destination, copy
    ///     byte ranges of the source into it with <c>UploadPartCopy</c>, and complete it. The bytes never pass through
    ///     this process. A failure aborts the upload so that no copied parts are left behind.
    /// </summary>
    private async Task MultipartCopyAsync(string sourceBucketName, string sourceObjectKey,
        string destinationBucketName, string destinationObjectKey, long sizeBytes,
        CancellationToken cancellationToken)
    {
        var partSize = CopyPartSizeFor(sizeBytes);
        var partCount = (int) ((sizeBytes + partSize - 1) / partSize);

        var initiated = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = destinationBucketName,
            Key = destinationObjectKey
        }, cancellationToken).ConfigureAwait(false);
        var uploadId = initiated.UploadId;

        try
        {
            var etags = new PartETag[partCount];
            await Parallel.ForEachAsync(Enumerable.Range(1, partCount),
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = ConcurrentPartCopies,
                    CancellationToken = cancellationToken
                },
                async (partNumber, token) =>
                {
                    var firstByte = (partNumber - 1) * partSize;
                    var lastByte = Math.Min(firstByte + partSize, sizeBytes) - 1;
                    var response = await s3.CopyPartAsync(new CopyPartRequest
                    {
                        SourceBucket = sourceBucketName,
                        SourceKey = sourceObjectKey,
                        DestinationBucket = destinationBucketName,
                        DestinationKey = destinationObjectKey,
                        UploadId = uploadId,
                        PartNumber = partNumber,
                        FirstByte = firstByte,
                        LastByte = lastByte
                    }, token).ConfigureAwait(false);
                    etags[partNumber - 1] = new PartETag(partNumber, response.ETag);
                }).ConfigureAwait(false);

            await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
            {
                BucketName = destinationBucketName,
                Key = destinationObjectKey,
                UploadId = uploadId,
                PartETags = etags.ToList()
            }, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await AbortMultipartUploadAsync(destinationBucketName, destinationObjectKey, uploadId,
                CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private Protocol SignedProtocol()
    {
        // The SDK signs https by default. A local store such as MiniStack answers plain http.
        return presigner.Client.Config.ServiceURL?.StartsWith("http://", StringComparison.OrdinalIgnoreCase) == true
            ? Protocol.HTTP
            : Protocol.HTTPS;
    }

    /// <summary>The preferred size of each copied part. Raised as needed to stay within <see cref="MaxParts" />.</summary>
    internal long MultipartCopyPartSizeBytes { get; init; } = 536_870_912;

    /// <summary>Objects above this are copied in parts. Lowered by tests to try multipart copies with small objects.</summary>
    internal long MultipartCopyThresholdBytes { get; init; } = MaxSingleCopySizeBytes;

    public void Dispose()
    {
        _transferUtility.Dispose();
    }

    public async Task<FileStorageUploadResult> UploadAsync(string bucketName, string objectKey, Stream content,
        long? contentLength = null, CancellationToken cancellationToken = default)
    {
        /*
         * Upload flow:
         *   Content --ReadAsync--> HashingStream --ReadAsync--> TransferUtility.UploadAsync
         *
         * Kestrel's Request.Body forbids synchronous reads by default (AllowSynchronousIO = false).
         * PutObjectAsync sync-reads InputStream when marshalling the body; see
         * https://github.com/aws/aws-sdk-net/issues/1452 and https://github.com/aws/aws-sdk-net/issues/1534.
         *
         * TransferUtility.UploadAsync reads non-seekable streams via ReadAsync and buffers at most one
         * multipart part (default 5 MB) at a time instead of loading the entire object into memory.
         * HashingStream forwards any synchronous SDK reads to ReadAsync on the upstream stream.
         */
        await using var hashingStream = new HashingStream(content);
        var resolvedContentLength = ResolveContentLength(hashingStream, contentLength);

        var request = new TransferUtilityUploadRequest
        {
            BucketName = bucketName,
            Key = objectKey,
            InputStream = hashingStream,
            AutoCloseStream = false,
            AutoResetStreamPosition = false,
            Headers =
            {
                ContentLength = resolvedContentLength
            }
        };

        await _transferUtility.UploadAsync(request, cancellationToken).ConfigureAwait(false);

        if (hashingStream.BytesRead != resolvedContentLength)
        {
            throw new InvalidOperationException(
                $"Upload stream ended after {hashingStream.BytesRead} bytes; Content-Length declared {resolvedContentLength}.");
        }

        return new FileStorageUploadResult
        {
            Sha256Checksum = hashingStream.GetSha256Hex()
        };
    }

    public async Task CopyAsync(string sourceBucketName, string sourceObjectKey, string destinationBucketName,
        string destinationObjectKey, CancellationToken cancellationToken = default)
    {
        var metadata = await s3.GetObjectMetadataAsync(sourceBucketName, sourceObjectKey, cancellationToken)
            .ConfigureAwait(false);
        var sizeBytes = metadata.ContentLength;
        if (sizeBytes <= MultipartCopyThresholdBytes)
        {
            await s3.CopyObjectAsync(sourceBucketName, sourceObjectKey, destinationBucketName, destinationObjectKey,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await MultipartCopyAsync(sourceBucketName, sourceObjectKey, destinationBucketName, destinationObjectKey,
            sizeBytes, cancellationToken).ConfigureAwait(false);
    }

    public Task DeleteAsync(string bucketName, string objectKey, CancellationToken cancellationToken = default)
    {
        return s3.DeleteObjectAsync(bucketName, objectKey, cancellationToken);
    }

    public async Task<Stream> OpenReadAsync(string bucketName, string objectKey,
        CancellationToken cancellationToken = default)
    {
        var response = await s3.GetObjectAsync(bucketName, objectKey, cancellationToken).ConfigureAwait(false);
        // Disposing the response stream releases the underlying HTTP response.
        return response.ResponseStream;
    }

    public async Task<byte[]> ReadAllBytesAsync(string bucketName, string objectKey,
        CancellationToken cancellationToken = default)
    {
        using var response = await s3.GetObjectAsync(bucketName, objectKey, cancellationToken).ConfigureAwait(false);
        await using var body = response.ResponseStream;
        using var buffer = new MemoryStream();
        await body.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
    }

    public async Task<string> GetPresignedDownloadUrlAsync(string bucketName, string objectKey, TimeSpan validity,
        string? downloadFileName = null, CancellationToken cancellationToken = default)
    {
        var request = new GetPreSignedUrlRequest
        {
            BucketName = bucketName,
            Key = objectKey,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.Add(validity),
            Protocol = SignedProtocol()
        };

        if (!string.IsNullOrWhiteSpace(downloadFileName))
        {
            var escapedFileName = downloadFileName.Replace("\"", "\\\"", StringComparison.Ordinal);
            request.ResponseHeaderOverrides = new ResponseHeaderOverrides
            {
                ContentDisposition = $"attachment; filename=\"{escapedFileName}\""
            };
        }

        cancellationToken.ThrowIfCancellationRequested();
        return await presigner.Client.GetPreSignedURLAsync(request);
    }

    public async Task<string> GetPresignedUploadUrlAsync(string bucketName, string objectKey, TimeSpan validity,
        CancellationToken cancellationToken = default)
    {
        var request = new GetPreSignedUrlRequest
        {
            BucketName = bucketName,
            Key = objectKey,
            Verb = HttpVerb.PUT,
            Expires = DateTime.UtcNow.Add(validity),
            Protocol = SignedProtocol()
        };
        cancellationToken.ThrowIfCancellationRequested();
        return await presigner.Client.GetPreSignedURLAsync(request);
    }

    public async Task<string> GetPresignedUploadUrlAsync(string bucketName, string objectKey, TimeSpan validity,
        long contentLength, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(contentLength);

        var request = new GetPreSignedUrlRequest
        {
            BucketName = bucketName,
            Key = objectKey,
            Verb = HttpVerb.PUT,
            Expires = DateTime.UtcNow.Add(validity),
            Protocol = SignedProtocol()
        };
        // A header on the request becomes a signed header of the URL, so S3 rejects a PUT whose Content-Length differs.
        request.Headers.ContentLength = contentLength;
        cancellationToken.ThrowIfCancellationRequested();
        return await presigner.Client.GetPreSignedURLAsync(request);
    }

    public async Task<long?> GetObjectSizeAsync(string bucketName, string objectKey,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var metadata = await s3.GetObjectMetadataAsync(bucketName, objectKey, cancellationToken)
                .ConfigureAwait(false);
            return metadata.ContentLength;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<string> StartMultipartUploadAsync(string bucketName, string objectKey,
        CancellationToken cancellationToken = default)
    {
        var response = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucketName,
            Key = objectKey
        }, cancellationToken).ConfigureAwait(false);
        return response.UploadId;
    }

    public async Task<string> GetPresignedPartUploadUrlAsync(string bucketName, string objectKey,
        string multipartUploadId, int partNumber, TimeSpan validity, CancellationToken cancellationToken = default)
    {
        var request = new GetPreSignedUrlRequest
        {
            BucketName = bucketName,
            Key = objectKey,
            Verb = HttpVerb.PUT,
            Expires = DateTime.UtcNow.Add(validity),
            Protocol = SignedProtocol(),
            UploadId = multipartUploadId,
            PartNumber = partNumber
        };
        cancellationToken.ThrowIfCancellationRequested();
        return await presigner.Client.GetPreSignedURLAsync(request);
    }

    public async Task<IReadOnlyList<FileStoragePart>?> ListPartsAsync(string bucketName, string objectKey,
        string multipartUploadId, CancellationToken cancellationToken = default)
    {
        var parts = new List<FileStoragePart>();
        string? marker = null;
        try
        {
            while (true)
            {
                var response = await s3.ListPartsAsync(new ListPartsRequest
                {
                    BucketName = bucketName,
                    Key = objectKey,
                    UploadId = multipartUploadId,
                    PartNumberMarker = marker
                }, cancellationToken).ConfigureAwait(false);
                parts.AddRange((response.Parts ?? [])
                    .Select(p => new FileStoragePart(p.PartNumber ?? 0, p.Size ?? 0, p.ETag)));
                if (response.IsTruncated != true || response.NextPartNumberMarker is null)
                {
                    return parts;
                }

                marker = response.NextPartNumberMarker.ToString();
            }
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // NoSuchUpload: the upload was already completed or aborted.
            return null;
        }
    }

    public async Task<IReadOnlyList<FileStorageMultipartUpload>> ListMultipartUploadsAsync(string bucketName,
        string prefix, CancellationToken cancellationToken = default)
    {
        var uploads = new List<FileStorageMultipartUpload>();
        string? keyMarker = null;
        string? uploadIdMarker = null;
        while (true)
        {
            var response = await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest
            {
                BucketName = bucketName,
                Prefix = prefix,
                KeyMarker = keyMarker,
                UploadIdMarker = uploadIdMarker
            }, cancellationToken).ConfigureAwait(false);
            uploads.AddRange((response.MultipartUploads ?? [])
                .Select(u => new FileStorageMultipartUpload(u.Key, u.UploadId, u.Initiated?.ToUniversalTime())));
            if (response.IsTruncated != true || response.NextKeyMarker is null)
            {
                break;
            }

            keyMarker = response.NextKeyMarker;
            uploadIdMarker = response.NextUploadIdMarker;
        }

        // S3 lists by key, then by start time. Oldest first suits a caller looking for uploads left behind.
        return uploads.OrderBy(u => u.InitiatedAtUtc ?? DateTime.MinValue).ToList();
    }

    public Task CompleteMultipartUploadAsync(string bucketName, string objectKey, string multipartUploadId,
        IReadOnlyList<FileStoragePart> parts, CancellationToken cancellationToken = default)
    {
        return s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucketName,
            Key = objectKey,
            UploadId = multipartUploadId,
            PartETags = parts.OrderBy(p => p.PartNumber).Select(p => new PartETag(p.PartNumber, p.ETag)).ToList()
        }, cancellationToken);
    }

    public async Task AbortMultipartUploadAsync(string bucketName, string objectKey, string multipartUploadId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await s3.AbortMultipartUploadAsync(bucketName, objectKey, multipartUploadId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // Already completed or aborted.
        }
    }

    /// <summary>The size of each copied part for an object of <paramref name="sizeBytes" />.</summary>
    internal long CopyPartSizeFor(long sizeBytes)
    {
        var partSize = Math.Max(MultipartCopyPartSizeBytes, MinPartSizeBytes);
        // Grow the parts when the preferred size would need more than the allowed number of them.
        return Math.Max(partSize, (sizeBytes + MaxParts - 1) / MaxParts);
    }
}