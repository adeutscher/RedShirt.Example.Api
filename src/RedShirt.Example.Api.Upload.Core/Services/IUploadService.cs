using RedShirt.Example.Api.Upload.Core.Models.Requests;
using RedShirt.Example.Api.Upload.Core.Models.Responses;

namespace RedShirt.Example.Api.Upload.Core.Services;

public interface IUploadService
{
    /// <summary>
    ///     Copies a <see cref="Models.UploadState.Verified" /> upload's file from the unverified bucket to the verified
    ///     bucket. Does not change the upload's state: report the move with <see cref="SubmitMoveReportAsync" />.
    /// </summary>
    /// <returns>The object key in the verified bucket.</returns>
    Task<string> CopyToVerifiedStorageAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Completes an <see cref="Models.UploadState.Uploading" /> upload once the client has sent its file: checks that
    ///     storage holds every part at its expected size, joins the parts, and records the upload as completed. Safe to
    ///     retry after a failure.
    /// </summary>
    Task<UploadSummaryModel> CompleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Starts an upload from its declared file name, size, and checksum, and returns presigned URLs that take the
    ///     file. Files above the configured threshold go in parts.
    /// </summary>
    Task<UploadStartModel> CreateAsync(UploadServiceCreateRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Signs fresh URLs for an <see cref="Models.UploadState.Uploading" /> upload's parts, for a client whose URLs
    ///     expired before it finished sending.
    /// </summary>
    Task<IReadOnlyList<UploadPartLinkModel>> GetUploadLinksAsync(UploadServiceUploadLinksRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Expires an <see cref="Models.UploadState.Uploading" /> upload created before
    ///     <paramref name="createdBeforeUtc" />: removes the open multipart upload and any object the client sent, and
    ///     records the upload as <see cref="Models.UploadState.Expired" />. Throws a conflict when the upload has moved on
    ///     or is newer than the cutoff, so a cleanup that races a completion leaves the upload alone.
    /// </summary>
    Task<UploadSummaryModel> ExpireAsync(Guid id, DateTime createdBeforeUtc,
        CancellationToken cancellationToken = default);

    Task<UploadSummaryModel> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    Task<UploadDetailsInternalModel> GetDetailsAsync(Guid id, CancellationToken cancellationToken = default);

    Task<UploadDownloadLinkModel> GetDownloadLinkAsync(Guid id, CancellationToken cancellationToken = default);

    Task<UploadSummaryModel> GetSummaryAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Opens the uploaded file's content for reading, from whichever bucket currently holds it. The caller disposes
    ///     the returned stream.
    /// </summary>
    Task<Stream> OpenContentAsync(Guid id, CancellationToken cancellationToken = default);

    Task PurgeAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Removes the unverified copy of a <see cref="Models.UploadState.Stored" /> upload's file, once the verified copy
    ///     is in place. Safe to repeat.
    /// </summary>
    Task RemoveUnverifiedCopyAsync(Guid id, CancellationToken cancellationToken = default);

    Task<UploadSearchResponse> SearchAsync(UploadServiceSearchRequest parameters, Guid? continuationToken,
        CancellationToken cancellationToken = default);

    Task<UploadSummaryModel> SubmitMoveReportAsync(UploadServiceMoveReportRequest request,
        CancellationToken cancellationToken = default);

    Task<UploadSummaryModel> SubmitVerdictAsync(UploadServiceVerdictRequest request,
        CancellationToken cancellationToken = default);
}