using FluentValidation;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Валидатор <see cref="CreateTenantCommand"/>.
/// </summary>
public class CreateTenantCommandValidator : AbstractValidator<CreateTenantCommand>
{
    private const int TenantNameMaxLength = 200;

    /// <summary>
    /// Initializes a new instance of the <see cref="CreateTenantCommandValidator"/> class.
    /// </summary>
    public CreateTenantCommandValidator()
    {
        RuleFor(x => x.UserId)
            .NotEmpty();

        RuleFor(x => x.TenantName)
            .NotEmpty()
            .MaximumLength(TenantNameMaxLength);
    }
}
