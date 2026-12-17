using FluentValidation;

namespace Delobytes.App.Backend.Catalog.Application.Commands.WorkRates;

/// <summary>
/// Validates the descriptive fields of a work rate update against the <c>WorkRates</c> columns.
/// </summary>
public class UpdateWorkRateCommandValidator : AbstractValidator<UpdateWorkRateCommand>
{
    private const int NameMaxLength = 200;

    public UpdateWorkRateCommandValidator()
    {
        RuleFor(x => x.Id)
            .NotEmpty();

        RuleFor(x => x.Name)
            .NotEmpty()
            .MaximumLength(NameMaxLength);
    }
}
