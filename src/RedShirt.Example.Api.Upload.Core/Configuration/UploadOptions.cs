namespace RedShirt.Example.Api.Upload.Core.Configuration;

public sealed class UploadOptions
{
    public const string ConfigurationSectionName = "Uploads";

    /// <summary>
    ///     When set, the largest file size, in bytes, that an upload may declare when it starts. Environment variable:
    ///     <c>UPLOADS__MAX_UPLOAD_SIZE_BYTES</c>.
    /// </summary>
    public long? MaxUploadSizeBytes { get; init; }

    /// <summary>
    ///     Bucket for files that have not yet been validated. Environment variable:
    ///     <c>UPLOADS__BUCKET_UNVERIFIED_ITEMS</c>.
    /// </summary>
    public string BucketUnverifiedItems { get; init; } = "unverified-uploads";

    /// <summary>
    ///     Bucket for validated files that have been moved to trusted storage. Environment variable:
    ///     <c>UPLOADS__BUCKET_VERIFIED_ITEMS</c>.
    /// </summary>
    public string BucketVerifiedItems { get; init; } = "verified-uploads";

    /// <summary>
    ///     Lifetime of presigned download URLs returned by GET <c>/uploads/{id}/download-link</c>.
    /// </summary>
    public int PresignedUrlLifetimeMinutes { get; init; } = 15;

    /// <summary>
    ///     Lifetime of the presigned URLs that take an upload's file, or its parts. A client whose URLs run out asks for
    ///     fresh ones with POST <c>/uploads/{id}/upload-links</c>. Environment variable:
    ///     <c>UPLOADS__UPLOAD_URL_LIFETIME_MINUTES</c>.
    /// </summary>
    public int UploadUrlLifetimeMinutes { get; init; } = 15;

    /// <summary>
    ///     A file whose declared size is above this is uploaded in parts. Environment variable:
    ///     <c>UPLOADS__MULTIPART_THRESHOLD_BYTES</c>.
    /// </summary>
    public long MultipartThresholdBytes { get; init; } = 100_000_000;

    /// <summary>
    ///     The size of every part but the last, from <see cref="MinPartSizeBytes" /> to <see cref="MaxPartSizeBytes" />.
    ///     Environment variable: <c>UPLOADS__MULTIPART_PART_SIZE_BYTES</c>.
    /// </summary>
    public long MultipartPartSizeBytes { get; init; } = 50_000_000;

    /*
     * The limits below are S3's. Azure Blob Storage block blobs and Google Cloud Storage XML multipart uploads have
     * their own, mostly looser, limits. A project on another store can adjust these to match.
     */

    /// <summary>The smallest part, except the last.</summary>
    public const long MinPartSizeBytes = 5_242_880;

    /// <summary>The largest part.</summary>
    public const long MaxPartSizeBytes = 5_368_709_120;

    /// <summary>The largest file sent by one presigned <c>PUT</c>. A larger file always goes in parts.</summary>
    public const long MaxSingleUploadSizeBytes = 5_368_709_120;

    /// <summary>The most parts in one upload.</summary>
    public const int MaxParts = 10_000;
}