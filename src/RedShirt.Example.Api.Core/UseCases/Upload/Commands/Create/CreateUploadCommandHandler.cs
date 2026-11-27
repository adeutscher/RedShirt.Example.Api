using RedShirt.Example.Api.Core.Cqrs;
using RedShirt.Example.Api.Upload.Core.Models.Requests;
using RedShirt.Example.Api.Upload.Core.Models.Responses;
using RedShirt.Example.Api.Upload.Core.Services;

namespace RedShirt.Example.Api.Core.UseCases.Upload.Commands.Create;

public sealed record CreateUploadCommand(
    string FileName,
    long FileSizeBytes,
    string Sha256Checksum,
    string UploadedByUserId,
    string UploadedByUsername,
    string UploaderIpAddress,
    string IdempotencyKey);

public interface ICreateUploadCommandHandler : ICqrsHandler<CreateUploadCommand, UploadStartModel>;

internal sealed class CreateUploadCommandHandler(
    IUploadService uploadService,
    ICoreRequestValidator coreRequestValidator) : ICreateUploadCommandHandler
{
    public async Task<UploadStartModel> Handle(CreateUploadCommand command,
        CancellationToken cancellationToken = default)
    {
        await coreRequestValidator.ValidateAsync(command, cancellationToken);
        return await uploadService.CreateAsync(new UploadServiceCreateRequest
        {
            FileName = command.FileName,
            FileSizeBytes = command.FileSizeBytes,
            Sha256Checksum = command.Sha256Checksum,
            UploadedByUserId = command.UploadedByUserId,
            UploadedByUsername = command.UploadedByUsername,
            UploaderIpAddress = command.UploaderIpAddress,
            IdempotencyKey = command.IdempotencyKey
        }, cancellationToken);
    }
}
