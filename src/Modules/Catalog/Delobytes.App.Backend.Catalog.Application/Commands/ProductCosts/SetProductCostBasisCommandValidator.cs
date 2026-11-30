using Delobytes.App.Backend.Catalog.Domain.Enums;
using FluentValidation;

namespace Delobytes.App.Backend.Catalog.Application.Commands.ProductCosts;

/// <summary>
/// Field-level validation only. Everything that depends on data already stored (whether the product
/// has a composition, which version is in force) is enforced in
/// <see cref="SetProductCostBasisCommandHandler"/>, next to the unique-constraint translation.
/// </summary>
public class SetProductCostBasisCommandValidator : AbstractValidator<SetProductCostBasisCommand>
{
    public SetProductCostBasisCommandValidator()
    {
        RuleFor(x => x.ProductId)
            .NotEmpty();

        RuleFor(x => x.Basis)
            .IsInEnum();

        RuleFor(x => x.DirectCostPerUnit)
            .NotNull()
            .When(x => x.Basis == CostBasis.DirectCost)
            .WithMessage("Укажите себестоимость единицы товара.");

        RuleFor(x => x.DirectCostPerUnit)
            .GreaterThanOrEqualTo(0)
            .When(x => x.DirectCostPerUnit.HasValue)
            .WithMessage("Себестоимость не может быть отрицательной.");
    }
}
