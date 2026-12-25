using FluentValidation;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Валидатор <see cref="CreateTenantCommand"/>.
/// </summary>
public class CreateTenantCommandValidator : AbstractValidator<CreateTenantCommand>
{
    private const int TenantNameMaxLength = 200;

    public CreateTenantCommandValidator()
    {
        RuleFor(x => x.UserId)
            .NotEmpty();

        RuleFor(x => x.TenantName)
            .NotEmpty()
            .MaximumLength(TenantNameMaxLength);
    }
}
