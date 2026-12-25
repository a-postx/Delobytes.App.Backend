using FluentValidation;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Валидатор <see cref="ConfirmEmailCommand"/>.
/// </summary>
public class ConfirmEmailCommandValidator : AbstractValidator<ConfirmEmailCommand>
{
    public ConfirmEmailCommandValidator()
    {
        RuleFor(x => x.Token)
            .NotEmpty()
            .MaximumLength(128);
    }
}
