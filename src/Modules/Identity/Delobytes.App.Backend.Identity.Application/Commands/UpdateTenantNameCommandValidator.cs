using FluentValidation;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Валидатор <see cref="UpdateTenantNameCommand"/>.
/// </summary>
public class UpdateTenantNameCommandValidator : AbstractValidator<UpdateTenantNameCommand>
{
    private const int NameMaxLength = 200;

    /// <summary>
    /// Initializes a new instance of the <see cref="UpdateTenantNameCommandValidator"/> class.
    /// </summary>
    public UpdateTenantNameCommandValidator()
    {
        RuleFor(x => x.TenantId)
            .NotEmpty();

        RuleFor(x => x.Name)
            .NotEmpty()
            .MaximumLength(NameMaxLength);
    }
}
