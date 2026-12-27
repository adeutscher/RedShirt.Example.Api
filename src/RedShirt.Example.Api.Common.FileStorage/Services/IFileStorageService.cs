namespace RedShirt.Example.Api.Common.FileStorage.Services;

/// <summary>
///     Platform-agnostic blob storage abstraction. The original design target was an S3-shaped API, but
///     implementations may wrap Azure Blob Storage, Google Cloud Storage, SeaweedFS, or similar services.
/// </summary>
public interface IFileStorageService
{
    /// <summary>
    ///     Aborts a multipart upload and removes the parts the store holds for it. Safe to repeat.
    /// </summary>
    Task AbortMultipartUploadAsync(string bucketName, string objectKey, string multipartUploadId,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Joins the given parts, in part number order, into one object at <paramref name="objectKey" />.
    /// </summary>
    Task CompleteMultipartUploadAsync(string bucketName, string objectKey, string multipartUploadId,
        IReadOnlyList<FileStoragePart> parts, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Copies an object within storage, possibly between buckets, without passing its bytes through the caller.
    ///     Implementations copy objects of any size the store holds, in parts where the store limits a single copy
    ///     (S3 copies at most 5 GiB in one request).
    /// </summary>
    Task CopyAsync(string sourceBucketName, string sourceObjectKey, string destinationBucketName,
        string destinationObjectKey, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Deletes the object at <paramref name="objectKey" /> from <paramref name="bucketName" />.
    /// </summary>
    Task DeleteAsync(string bucketName, string objectKey, CancellationToken cancellationToken = default);

    /// <summary>
    ///     The object's size in bytes, or null when there is no object at <paramref name="objectKey" />.
    /// </summary>
    Task<long?> GetObjectSizeAsync(string bucketName, string objectKey, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Returns a time-limited URL that allows direct download of the object without streaming through the API.
    ///     Presigned URLs are supported by AWS S3, Azure Blob Storage, Google Cloud Storage, SeaweedFS, and others.
    /// </summary>
    /// <param name="downloadFileName">
    ///     Optional file name suggested to the client via <c>Content-Disposition</c> on the presigned response.
    /// </param>
    Task<string> GetPresignedDownloadUrlAsync(string bucketName, string objectKey, TimeSpan validity,
        string? downloadFileName = null, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Returns a time-limited URL that takes one part of a multipart upload by <c>PUT</c>.
    /// </summary>
    /// <param name="partNumber">The part's number, counted from 1.</param>
    Task<string> GetPresignedPartUploadUrlAsync(string bucketName, string objectKey, string multipartUploadId,
        int partNumber, TimeSpan validity, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Returns a time-limited URL that takes the whole object by <c>PUT</c> straight from the client, without the
    ///     bytes passing through the API. Most object stores can sign such a URL (S3 and SeaweedFS presigned URLs, Azure Blob
    ///     Storage SAS, Google Cloud Storage signed URLs).
    /// </summary>
    Task<string> GetPresignedUploadUrlAsync(string bucketName, string objectKey, TimeSpan validity,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Returns a time-limited URL that takes the whole object by <c>PUT</c>, like
    ///     <see cref="GetPresignedUploadUrlAsync(string, string, TimeSpan, CancellationToken)" />, but bound to
    ///     <paramref name="contentLength" />: the signature covers the <c>Content-Length</c> header, so the store refuses
    ///     an upload of any other size. Use it when the size is known before the upload starts, so that a client cannot
    ///     send more than it declared.
    /// </summary>
    /// <param name="contentLength">The exact number of bytes the client must send.</param>
    Task<string> GetPresignedUploadUrlAsync(string bucketName, string objectKey, TimeSpan validity, long contentLength,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     The multipart uploads still open in <paramref name="bucketName" /> for object keys that start with
    ///     <paramref name="prefix" />, oldest first. Use it to find uploads that were started and never completed or
    ///     aborted, so that they can be aborted with <see cref="AbortMultipartUploadAsync" />.
    /// </summary>
    /// <param name="prefix">Key prefix to search under. An empty prefix lists every open upload in the bucket.</param>
    Task<IReadOnlyList<FileStorageMultipartUpload>> ListMultipartUploadsAsync(string bucketName, string prefix,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     The parts the store holds for a multipart upload, or null when the store no longer knows the upload (it was
    ///     completed or aborted).
    /// </summary>
    Task<IReadOnlyList<FileStoragePart>?> ListPartsAsync(string bucketName, string objectKey,
        string multipartUploadId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Opens the object at <paramref name="objectKey" /> in <paramref name="bucketName" /> for reading, without
    ///     buffering the whole object in memory. The caller disposes the returned stream.
    /// </summary>
    Task<Stream> OpenReadAsync(string bucketName, string objectKey, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Reads the whole object at <paramref name="objectKey" /> into memory. Meant for objects known to be small, such
    ///     as a configuration document or a thumbnail. Use <see cref="OpenReadAsync" /> for anything that could be large,
    ///     and a presigned download URL to hand a file to a client.
    /// </summary>
    Task<byte[]> ReadAllBytesAsync(string bucketName, string objectKey, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Starts an upload that the client sends in numbered parts, and returns the store's id for it. The id stays with
    ///     the API: clients only ever see the part URLs.
    /// </summary>
    Task<string> StartMultipartUploadAsync(string bucketName, string objectKey,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Streams <paramref name="content" /> into <paramref name="bucketName" /> at
    ///     <paramref name="objectKey" /> without buffering the entire payload in memory.
    /// </summary>
    /// <param name="contentLength">
    ///     Known byte length of <paramref name="content" />. Required when the stream is not seekable
    ///     (for example HTTP request bodies).
    /// </param>
    Task<FileStorageUploadResult> UploadAsync(string bucketName, string objectKey, Stream content,
        long? contentLength = null, CancellationToken cancellationToken = default);
}

/// <summary>
///     One part a store holds for a multipart upload. <see cref="ETag" /> is the store's tag for the part, needed to
///     complete the upload.
/// </summary>
public sealed record FileStoragePart(int PartNumber, long SizeBytes, string ETag);

/// <summary>
///     A multipart upload the store still holds open. <see cref="MultipartUploadId" /> is the store's id for it, as
///     returned by <see cref="IFileStorageService.StartMultipartUploadAsync" />.
/// </summary>
public sealed record FileStorageMultipartUpload(string ObjectKey, string MultipartUploadId, DateTime? InitiatedAtUtc);

public sealed class FileStorageUploadResult
{
    public required string Sha256Checksum { get; init; }
}