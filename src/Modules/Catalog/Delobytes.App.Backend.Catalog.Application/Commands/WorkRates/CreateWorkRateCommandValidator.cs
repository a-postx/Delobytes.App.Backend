using FluentValidation;

namespace Delobytes.App.Backend.Catalog.Application.Commands.WorkRates;

/// <summary>
/// Field-level validation for the work rate creation command. ValidFrom against the tenant
/// calendar and name uniqueness remain business rules of the handler.
/// </summary>
public class CreateWorkRateCommandValidator : AbstractValidator<CreateWorkRateCommand>
{
    private const int NameMaxLength = 200;

    public CreateWorkRateCommandValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty()
            .MaximumLength(NameMaxLength);

        RuleFor(x => x.DailyWage)
            .GreaterThan(0m)
            .WithMessage("Дневная ставка должна быть больше нуля.");

        RuleFor(x => x.ValidFrom)
            .NotEqual(default(DateOnly))
            .WithMessage("Укажите дату начала действия ставки.");
    }
}
