using FluentValidation;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Password policy shared by every command that sets a password. Both the change-password and
/// reset-password validators delegate here, so the rules cannot drift apart.
/// </summary>
internal static class PasswordValidationRules
{
    /// <summary>
    /// Applies the password policy to a rule builder.
    /// </summary>
    /// <typeparam name="T">Validated command type.</typeparam>
    /// <param name="builder">Rule builder for the password property.</param>
    /// <returns>The same builder for chaining.</returns>
    public static IRuleBuilderOptions<T, string> ApplyPasswordPolicy<T>(
        this IRuleBuilder<T, string> builder)
    {
        return builder.NotEmpty();
    }
}

/// <summary>
/// Валидатор <see cref="ResetPasswordCommand"/>.
/// </summary>
public class ResetPasswordCommandValidator : AbstractValidator<ResetPasswordCommand>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ResetPasswordCommandValidator"/> class.
    /// </summary>
    public ResetPasswordCommandValidator()
    {
        RuleFor(x => x.Token)
            .NotEmpty()
            .MaximumLength(128);

        RuleFor(x => x.NewPassword)
            .ApplyPasswordPolicy();
    }
}

/// <summary>
/// Валидатор <see cref="ResendEmailConfirmationCommand"/>.
/// </summary>
public class ResendEmailConfirmationCommandValidator : AbstractValidator<ResendEmailConfirmationCommand>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ResendEmailConfirmationCommandValidator"/> class.
    /// </summary>
    public ResendEmailConfirmationCommandValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(256);
    }
}

/// <summary>
/// Валидатор <see cref="ForgotPasswordCommand"/>.
/// </summary>
public class ForgotPasswordCommandValidator : AbstractValidator<ForgotPasswordCommand>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ForgotPasswordCommandValidator"/> class.
    /// </summary>
    public ForgotPasswordCommandValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(256);
    }
}
