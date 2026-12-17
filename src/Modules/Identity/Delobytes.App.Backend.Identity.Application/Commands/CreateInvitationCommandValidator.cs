using FluentValidation;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Валидатор <see cref="CreateInvitationCommand"/>.
/// </summary>
public class CreateInvitationCommandValidator : AbstractValidator<CreateInvitationCommand>
{
    private const int EmailMaxLength = 256;

    /// <summary>
    /// Initializes a new instance of the <see cref="CreateInvitationCommandValidator"/> class.
    /// </summary>
    public CreateInvitationCommandValidator()
    {
        RuleFor(x => x.TenantId)
            .NotEmpty();

        RuleFor(x => x.InvitedByUserId)
            .NotEmpty();

        RuleFor(x => x.Email)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(EmailMaxLength);

        RuleFor(x => x.Role)
            .IsInEnum();
    }
}
