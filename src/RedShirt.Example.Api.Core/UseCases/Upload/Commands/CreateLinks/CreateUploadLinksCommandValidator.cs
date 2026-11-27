using FluentValidation;
using RedShirt.Example.Api.Upload.Core.Configuration;

namespace RedShirt.Example.Api.Core.UseCases.Upload.Commands.CreateLinks;

public class CreateUploadLinksCommandValidator : AbstractValidator<CreateUploadLinksCommand>
{
    public CreateUploadLinksCommandValidator()
    {
        RuleFor(x => x.UploadId).NotEmpty();
        RuleFor(x => x.PartNumbers).NotNull();
        RuleFor(x => x.PartNumbers.Count).LessThanOrEqualTo(UploadOptions.MaxParts)
            .When(x => x.PartNumbers is not null);
        RuleForEach(x => x.PartNumbers).InclusiveBetween(1, UploadOptions.MaxParts);
    }
}
