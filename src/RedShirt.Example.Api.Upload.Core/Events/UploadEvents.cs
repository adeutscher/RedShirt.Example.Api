using System.Text.Json.Serialization;

namespace RedShirt.Example.Api.Upload.Core.Events;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UploadEventType
{
    Created,
    Completed,
    Validated,
    Rejected,
    Stored,
    Deleted,
    Expired
}

public sealed class UploadCreatedEvent
{
    public required Guid UploadId { get; init; }
    public required string UploadedByUserId { get; init; }
    public required string UploadedByUsername { get; init; }
    public required string UploaderIpAddress { get; init; }
    public required string FileName { get; init; }
    public required string IdempotencyKey { get; init; }

    /*
     * The fields below describe a presigned upload. They are null on events written by the earlier streamed uploads,
     * which completed within the same request.
     */

    /// <summary>The file size the client declared when it started the upload.</summary>
    public long? DeclaredFileSizeBytes { get; init; }

    /// <summary>The SHA-256 checksum the client declared, in lowercase hex. The validation job checks it.</summary>
    public string? DeclaredSha256Checksum { get; init; }

    /// <summary>Where the client's file goes in the unverified bucket.</summary>
    public string? StorageObjectKey { get; init; }

    /// <summary>The store's id for a multipart upload, or null when the file goes in one <c>PUT</c>.</summary>
    public string? MultipartUploadId { get; init; }

    /// <summary>The size of every part but the last. For a single <c>PUT</c>, the file size.</summary>
    public long? PartSizeBytes { get; init; }

    /// <summary>The number of parts. 1 for a single <c>PUT</c>.</summary>
    public int? PartCount { get; init; }
}

public sealed class UploadCompletedEvent
{
    public required Guid UploadId { get; init; }
    public required string StorageObjectKey { get; init; }
    public required string Sha256Checksum { get; init; }
    public required long FileSizeBytes { get; init; }
}

public sealed class UploadValidatedEvent
{
    public required Guid UploadId { get; init; }
}

public sealed class UploadRejectedEvent
{
    public required Guid UploadId { get; init; }
}

public sealed class UploadStoredEvent
{
    public required Guid UploadId { get; init; }
    public required string VerifiedStorageObjectKey { get; init; }
}

public sealed class UploadDeletedEvent
{
    public required Guid UploadId { get; init; }
}

/// <summary>
///     The upload stayed <see cref="Models.UploadState.Uploading" /> past the configured expiry, and the cleanup removed
///     whatever storage held for it.
/// </summary>
public sealed class UploadExpiredEvent
{
    public required Guid UploadId { get; init; }
}

public sealed class UploadPurgedEvent
{
    public required Guid UploadId { get; init; }
}