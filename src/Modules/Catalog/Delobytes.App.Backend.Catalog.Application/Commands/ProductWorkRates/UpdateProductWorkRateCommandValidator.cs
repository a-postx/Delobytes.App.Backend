using FluentValidation;

namespace Delobytes.App.Backend.Catalog.Application.Commands.ProductWorkRates;

/// <summary>
/// Field-level validation only, no database or tenant-clock access. The "not in the past" and
/// "latest version" restrictions depend on data resolved by the handler and stay there.
/// </summary>
public class UpdateProductWorkRateCommandValidator : AbstractValidator<UpdateProductWorkRateCommand>
{
    public UpdateProductWorkRateCommandValidator()
    {
        RuleFor(x => x.Id)
            .NotEmpty();

        RuleFor(x => x.WorkRateId)
            .NotEmpty();

        RuleFor(x => x.AssemblyRatePerDay)
            .GreaterThan(0)
            .WithMessage("Норма выработки в день должна быть больше нуля.");

        RuleFor(x => x.ValidFrom)
            .NotEqual(default(DateOnly))
            .WithMessage("Укажите дату начала действия нормы.");
    }
}
