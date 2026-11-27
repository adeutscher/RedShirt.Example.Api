namespace RedShirt.Example.Api.Upload.Core.Models.Responses;

/// <summary>
///     A started upload: the upload as it stands, in <see cref="UploadState.Uploading" />, and where to send the file.
///     After sending every part, the client completes the upload with POST <c>/uploads/{id}/completions</c>.
/// </summary>
public sealed class UploadStartModel
{
    public required UploadSummaryModel Upload { get; init; }

    /// <summary>True when the file goes in several parts, false when it goes in one <c>PUT</c>.</summary>
    public required bool IsMultipart { get; init; }

    /// <summary>The size of every part but the last.</summary>
    public required long PartSizeBytes { get; init; }

    public required int PartCount { get; init; }
    public required IReadOnlyList<UploadPartLinkModel> Parts { get; init; }
}
