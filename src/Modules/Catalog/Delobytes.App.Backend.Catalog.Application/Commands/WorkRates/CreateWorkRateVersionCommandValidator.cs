using FluentValidation;

namespace Delobytes.App.Backend.Catalog.Application.Commands.WorkRates;

/// <summary>
/// Field-level validation for a new work rate version.
/// </summary>
public class CreateWorkRateVersionCommandValidator : AbstractValidator<CreateWorkRateVersionCommand>
{
    public CreateWorkRateVersionCommandValidator()
    {
        RuleFor(x => x.WorkRateId)
            .NotEmpty();

        RuleFor(x => x.DailyWage)
            .GreaterThan(0m)
            .WithMessage("Дневная ставка должна быть больше нуля.");

        RuleFor(x => x.ValidFrom)
            .NotEqual(default(DateOnly))
            .WithMessage("Укажите дату начала действия ставки.");
    }
}
