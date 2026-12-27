namespace RedShirt.Example.Api.Upload.Core.Models.Responses;

/// <summary>
///     Full upload details including storage coordinates and uploader metadata.
/// </summary>
public sealed class UploadDetailsInternalModel
{
    public required Guid Id { get; init; }

    public required DateTime DateCreatedUtc { get; init; }
    public required string UploadedByUserId { get; init; }
    public required string UploadedByUsername { get; init; }
    public required string UploaderIpAddress { get; init; }
    public required string FileName { get; init; }

    public DateTime? DateCompletedUtc { get; init; }
    public string? StorageObjectKey { get; init; }
    public string? Sha256Checksum { get; init; }

    public DateTime? DateValidatedUtc { get; init; }

    public DateTime? DateRejectedUtc { get; init; }

    public DateTime? DateStoredUtc { get; init; }
    public string? VerifiedStorageObjectKey { get; init; }

    public DateTime? DateDeletedUtc { get; init; }

    public DateTime? DateExpiredUtc { get; init; }
}