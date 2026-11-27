namespace RedShirt.Example.Api.Upload.Core.Models.Requests;

public sealed class UploadServiceUploadLinksRequest
{
    public required Guid UploadId { get; init; }

    /// <summary>The part numbers to sign, counted from 1. Empty signs every part.</summary>
    public IReadOnlyList<int> PartNumbers { get; init; } = [];
}
