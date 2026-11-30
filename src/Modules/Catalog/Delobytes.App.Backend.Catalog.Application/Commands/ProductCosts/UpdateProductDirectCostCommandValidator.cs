using FluentValidation;

namespace Delobytes.App.Backend.Catalog.Application.Commands.ProductCosts;

public class UpdateProductDirectCostCommandValidator : AbstractValidator<UpdateProductDirectCostCommand>
{
    public UpdateProductDirectCostCommandValidator()
    {
        RuleFor(x => x.Id)
            .NotEmpty();

        RuleFor(x => x.AmountPerUnit)
            .GreaterThanOrEqualTo(0)
            .WithMessage("Себестоимость не может быть отрицательной.");
    }
}
