using FluentValidation;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Валидатор <see cref="ConfirmEmailCommand"/>.
/// </summary>
public class ConfirmEmailCommandValidator : AbstractValidator<ConfirmEmailCommand>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ConfirmEmailCommandValidator"/> class.
    /// </summary>
    public ConfirmEmailCommandValidator()
    {
        RuleFor(x => x.Token)
            .NotEmpty()
            .MaximumLength(128);
    }
}
