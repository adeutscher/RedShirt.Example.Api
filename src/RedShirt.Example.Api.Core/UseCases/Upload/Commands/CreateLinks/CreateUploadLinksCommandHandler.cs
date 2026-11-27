using RedShirt.Example.Api.Core.Cqrs;
using RedShirt.Example.Api.Upload.Core.Models.Requests;
using RedShirt.Example.Api.Upload.Core.Models.Responses;
using RedShirt.Example.Api.Upload.Core.Services;

namespace RedShirt.Example.Api.Core.UseCases.Upload.Commands.CreateLinks;

/// <param name="UploadId">The upload, still in the Uploading state.</param>
/// <param name="PartNumbers">The parts to sign, counted from 1. Empty signs every part.</param>
public sealed record CreateUploadLinksCommand(Guid UploadId, IReadOnlyList<int> PartNumbers);

public interface ICreateUploadLinksCommandHandler
    : ICqrsHandler<CreateUploadLinksCommand, IReadOnlyList<UploadPartLinkModel>>;

internal sealed class CreateUploadLinksCommandHandler(
    IUploadService uploadService,
    ICoreRequestValidator coreRequestValidator) : ICreateUploadLinksCommandHandler
{
    public async Task<IReadOnlyList<UploadPartLinkModel>> Handle(CreateUploadLinksCommand command,
        CancellationToken cancellationToken = default)
    {
        await coreRequestValidator.ValidateAsync(command, cancellationToken);
        return await uploadService.GetUploadLinksAsync(new UploadServiceUploadLinksRequest
        {
            UploadId = command.UploadId,
            PartNumbers = command.PartNumbers
        }, cancellationToken);
    }
}
