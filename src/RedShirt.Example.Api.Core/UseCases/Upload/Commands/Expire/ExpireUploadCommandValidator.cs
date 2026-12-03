using FluentValidation;

namespace RedShirt.Example.Api.Core.UseCases.Upload.Commands.Expire;

public class ExpireUploadCommandValidator : AbstractValidator<ExpireUploadCommand>
{
    public ExpireUploadCommandValidator()
    {
        RuleFor(x => x.UploadId).NotEmpty();
        RuleFor(x => x.CreatedBeforeUtc).NotEmpty();
    }
}
