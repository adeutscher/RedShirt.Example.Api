using FluentValidation;

namespace RedShirt.Example.Api.Core.UseCases.Upload.Commands.Complete;

public class CompleteUploadCommandValidator : AbstractValidator<CompleteUploadCommand>
{
    public CompleteUploadCommandValidator()
    {
        RuleFor(x => x.UploadId).NotEmpty();
    }
}
