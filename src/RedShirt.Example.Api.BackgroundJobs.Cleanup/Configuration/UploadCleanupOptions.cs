namespace RedShirt.Example.Api.BackgroundJobs.Cleanup.Configuration;

/// <summary>
///     Settings for expiring uploads that were started but never completed. Environment variables use the
///     <c>UPLOADS__</c> prefix, shared with the other upload settings.
/// </summary>
public sealed class UploadCleanupOptions
{
    public const string ConfigurationSectionName = "Uploads";

    /// <summary>
    ///     Abandoned uploads are only expired when this is true. Environment variable: <c>UPLOADS__CLEANUP_ENABLED</c>.
    /// </summary>
    public bool CleanupEnabled { get; init; }

    /// <summary>
    ///     An upload still <c>Uploading</c> this many hours after it started is expired. It is counted from the start, not
    ///     from the last part sent, so it must allow for the slowest upload a client is expected to finish. At least 1, and
    ///     longer than <c>UPLOADS__UPLOAD_URL_LIFETIME_MINUTES</c>. Environment variable:
    ///     <c>UPLOADS__ABANDONED_UPLOAD_EXPIRY_HOURS</c>.
    /// </summary>
    public int AbandonedUploadExpiryHours { get; init; } = 24;
}
