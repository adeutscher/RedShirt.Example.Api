using RedShirt.Example.Api.Core.Cqrs;
using RedShirt.Example.Api.Upload.Core.Models.Responses;
using RedShirt.Example.Api.Upload.Core.Services;

namespace RedShirt.Example.Api.Core.UseCases.Upload.Commands.Complete;

public sealed record CompleteUploadCommand(Guid UploadId);

public interface ICompleteUploadCommandHandler : ICqrsHandler<CompleteUploadCommand, UploadSummaryModel>;

internal sealed class CompleteUploadCommandHandler(
    IUploadService uploadService,
    ICoreRequestValidator coreRequestValidator) : ICompleteUploadCommandHandler
{
    public async Task<UploadSummaryModel> Handle(CompleteUploadCommand command,
        CancellationToken cancellationToken = default)
    {
        await coreRequestValidator.ValidateAsync(command, cancellationToken);
        return await uploadService.CompleteAsync(command.UploadId, cancellationToken);
    }
}
