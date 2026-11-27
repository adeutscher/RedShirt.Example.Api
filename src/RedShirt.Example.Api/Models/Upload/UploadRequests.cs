using RedShirt.Example.Api.Upload.Core.Models;

namespace RedShirt.Example.Api.Models.Upload;

public sealed class UploadSearchRequest
{
    public int PageSize { get; init; }
    public DateTime? CreatedBeforeUtc { get; init; }
    public DateTime? CreatedAfterUtc { get; init; }
    public DateTime? UpdatedBeforeUtc { get; init; }
    public DateTime? UpdatedAfterUtc { get; init; }
    public Guid? Id { get; init; }
    public UploadState? State { get; init; }
    public string? UploadedByUserId { get; init; }
    public string? FileName { get; init; }
    public string? Sha256Checksum { get; init; }
    public long? FileSizeBytes { get; init; }
    public long? FileSizeBytesGreaterThan { get; init; }
    public long? FileSizeBytesLessThan { get; init; }
    public bool? IsValidated { get; init; }
    public bool? IsRejected { get; init; }
    public Guid? ContinuationToken { get; init; }
}

public sealed class UploadVerdictRequest
{
    public required bool Approved { get; init; }
}

public sealed class UploadMoveReportRequest
{
    public required string VerifiedStorageObjectKey { get; init; }
}

/// <summary>
///     Starts an upload. The file itself goes straight to storage through the presigned URLs in the response.
/// </summary>
public sealed class UploadCreateRequest
{
    public required string FileName { get; init; }

    /// <summary>The file's exact size in bytes. Storage must hold exactly this many bytes at completion.</summary>
    public required long FileSizeBytes { get; init; }

    /// <summary>The file's SHA-256 checksum in hex. The validation job rejects a file that does not match it.</summary>
    public required string Sha256Checksum { get; init; }
}

public sealed class UploadLinksRequest
{
    /// <summary>The parts to sign, counted from 1. Empty or left out signs every part.</summary>
    public IReadOnlyList<int>? PartNumbers { get; init; }
}
