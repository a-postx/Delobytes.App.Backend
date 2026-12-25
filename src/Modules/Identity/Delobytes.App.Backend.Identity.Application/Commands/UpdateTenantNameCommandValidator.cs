using FluentValidation;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Валидатор <see cref="UpdateTenantNameCommand"/>.
/// </summary>
public class UpdateTenantNameCommandValidator : AbstractValidator<UpdateTenantNameCommand>
{
    private const int NameMaxLength = 200;

    public UpdateTenantNameCommandValidator()
    {
        RuleFor(x => x.TenantId)
            .NotEmpty();

        RuleFor(x => x.Name)
            .NotEmpty()
            .MaximumLength(NameMaxLength);
    }
}
