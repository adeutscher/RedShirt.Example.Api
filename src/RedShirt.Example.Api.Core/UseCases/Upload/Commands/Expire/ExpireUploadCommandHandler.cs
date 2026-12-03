using RedShirt.Example.Api.Core.Cqrs;
using RedShirt.Example.Api.Upload.Core.Models.Responses;
using RedShirt.Example.Api.Upload.Core.Services;

namespace RedShirt.Example.Api.Core.UseCases.Upload.Commands.Expire;

/// <summary>
///     Expires an upload left <c>Uploading</c> since before <paramref name="CreatedBeforeUtc" />.
/// </summary>
public sealed record ExpireUploadCommand(Guid UploadId, DateTime CreatedBeforeUtc);

public interface IExpireUploadCommandHandler : ICqrsHandler<ExpireUploadCommand, UploadSummaryModel>;

internal sealed class ExpireUploadCommandHandler(
    IUploadService uploadService,
    ICoreRequestValidator coreRequestValidator) : IExpireUploadCommandHandler
{
    public async Task<UploadSummaryModel> Handle(ExpireUploadCommand command,
        CancellationToken cancellationToken = default)
    {
        await coreRequestValidator.ValidateAsync(command, cancellationToken);
        return await uploadService.ExpireAsync(command.UploadId, command.CreatedBeforeUtc, cancellationToken);
    }
}
