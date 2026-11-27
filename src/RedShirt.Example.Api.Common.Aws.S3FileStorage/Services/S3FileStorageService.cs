using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Transfer;
using RedShirt.Example.Api.Common.Aws.S3FileStorage.Helpers;
using RedShirt.Example.Api.Common.FileStorage.Services;

namespace RedShirt.Example.Api.Common.Aws.S3FileStorage.Services;

/// <param name="s3">The client the service talks to.</param>
/// <param name="presigner">The client that signs URLs for API clients. See <see cref="S3PresigningClient" />.</param>
internal sealed class S3FileStorageService(IAmazonS3 s3, S3PresigningClient presigner) : IFileStorageService, IDisposable
{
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

    public Task CopyAsync(string sourceBucketName, string sourceObjectKey, string destinationBucketName,
        string destinationObjectKey, CancellationToken cancellationToken = default)
    {
        // A single CopyObject request handles objects up to 5 GB. Larger objects would need a multipart copy.
        return s3.CopyObjectAsync(sourceBucketName, sourceObjectKey, destinationBucketName, destinationObjectKey,
            cancellationToken);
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

    private Protocol SignedProtocol()
    {
        // The SDK signs https by default. A local store such as MiniStack answers plain http.
        return presigner.Client.Config.ServiceURL?.StartsWith("http://", StringComparison.OrdinalIgnoreCase) == true
            ? Protocol.HTTP
            : Protocol.HTTPS;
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
}