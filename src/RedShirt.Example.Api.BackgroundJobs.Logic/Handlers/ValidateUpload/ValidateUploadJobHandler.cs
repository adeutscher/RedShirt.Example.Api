using Microsoft.Extensions.Logging;
using RedShirt.Example.Api.BackgroundJobs.Core.Models;
using RedShirt.Example.Api.BackgroundJobs.Logic.Services;
using RedShirt.Example.Api.BackgroundJobs.Submission.Core.Models.Parameters;

namespace RedShirt.Example.Api.BackgroundJobs.Logic.Handlers.ValidateUpload;

/// <summary>
///     Checks a completed upload and submits a verdict. A worker outside the API does the same through
///     GET <c>/uploads/{id}</c>, GET <c>/uploads/{id}/download-link</c>, and POST <c>/uploads/{id}/verdicts</c>.
/// </summary>
internal sealed class ValidateUploadJobHandler(
    IUploadValidationService uploadValidationService,
    IBackgroundJobStatusService statusService,
    ILogger<ValidateUploadJobHandler> logger) : BackgroundJobHandler<ValidateUploadJobParameters>(statusService)
{
    protected override async Task<IJobLogicRunnerResponse> HandleAsync(ValidateUploadJobParameters parameters,
        IJobModel job, CancellationToken cancellationToken)
    {
        if (parameters.UploadId == Guid.Empty)
        {
            return new JobLogicRunnerResponse
            {
                Result = JobResult.InvalidData,
                Detail = "Upload id cannot be empty."
            };
        }

        if (!await uploadValidationService.IsAwaitingValidationAsync(parameters.UploadId, cancellationToken))
        {
            // Nothing left to do. Treated as success so that a repeated job is harmless.
            return new JobLogicRunnerResponse
            {
                Result = JobResult.Success,
                Detail = "Upload is no longer awaiting validation."
            };
        }

        /*
         * The uploader declared the checksum when it started the upload, and sent the bytes straight to storage. The
         * content is hashed while it is inspected, in the same pass, so a file that does not match its declared
         * checksum is rejected along with one that fails inspection.
         */
        var declaredChecksum = await uploadValidationService.GetDeclaredSha256ChecksumAsync(parameters.UploadId,
            cancellationToken);
        bool contentIsValid;
        string actualChecksum;
        await using (var content = await uploadValidationService.OpenContentAsync(parameters.UploadId,
                         cancellationToken))
        await using (var hashingContent = new Sha256ReadThroughStream(content))
        {
            contentIsValid = await UploadContentInspector.IsValidAsync(hashingContent, cancellationToken);
            actualChecksum = await hashingContent.DrainAndGetSha256HexAsync(cancellationToken);
        }

        var checksumMatches = string.IsNullOrWhiteSpace(declaredChecksum)
                              || string.Equals(declaredChecksum, actualChecksum, StringComparison.OrdinalIgnoreCase);
        var approved = contentIsValid && checksumMatches;

        await uploadValidationService.SubmitVerdictAsync(parameters.UploadId, approved, cancellationToken);
        logger.LogInformation(
            "Upload {UploadId} validated: approved={Approved} checksumMatches={ChecksumMatches}",
            parameters.UploadId, approved, checksumMatches);

        if (!checksumMatches)
        {
            return new JobLogicRunnerResponse
            {
                Result = JobResult.Success,
                Detail = $"Rejected: the content's SHA-256 is {actualChecksum}, not the declared {declaredChecksum}."
            };
        }

        return new JobLogicRunnerResponse
        {
            Result = JobResult.Success,
            Detail = approved
                ? "Approved."
                : $"Rejected: the document does not contain \"{UploadContentInspector.RequiredWord}\"."
        };
    }
}