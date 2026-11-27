namespace RedShirt.Example.Api.Upload.Core.Models.Responses;

/// <summary>
///     One slice of the file and the presigned URL that takes it by <c>PUT</c>. The client sends the bytes from
///     <see cref="OffsetBytes" /> for <see cref="SizeBytes" /> bytes, with no extra headers, which would break the
///     signature.
/// </summary>
public sealed class UploadPartLinkModel
{
    /// <summary>The part's number, counted from 1.</summary>
    public required int PartNumber { get; init; }

    public required long OffsetBytes { get; init; }
    public required long SizeBytes { get; init; }
    public required string UploadUrl { get; init; }
    public required DateTime ExpiresAtUtc { get; init; }
}
