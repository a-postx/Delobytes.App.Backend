using System.Text;
using FluentValidation;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Password policy shared by every command that sets a password. Registration, change-password and
/// reset-password validators delegate here, so the rules cannot drift apart. The frontend mirrors
/// these constants and messages in src/utils/passwordPolicy.ts.
/// </summary>
internal static class PasswordValidationRules
{
    /// <summary>Minimum password length in characters.</summary>
    public const int MinLength = 12;

    /// <summary>Maximum password length in UTF-8 bytes, imposed by bcrypt.</summary>
    public const int MaxUtf8Bytes = 72;

    private static readonly HashSet<string> CommonPasswords = new(StringComparer.OrdinalIgnoreCase)
    {
        "password1234",
        "password123!",
        "password12345",
        "password123456",
        "qwerty123456",
        "qwerty1234567",
        "123456789012",
        "1234567890123",
        "1q2w3e4r5t6y",
        "1q2w3e4r5t6y7u",
        "qazwsx123456",
        "letmein12345",
        "welcome12345",
        "admin1234567",
        "administrator1",
        "q1w2e3r4t5y6",
        "112233445566",
        "aaaaaa111111",
        "abc123abc123",
        "iloveyou1234",
    };

    /// <summary>
    /// Applies the password policy to a rule builder. Validation stops at the first violated rule
    /// so the client receives one actionable message per password field.
    /// </summary>
    /// <typeparam name="T">Validated command type.</typeparam>
    /// <param name="builder">Rule builder for the password property.</param>
    /// <returns>The same builder for chaining.</returns>
    public static IRuleBuilderOptions<T, string> ApplyPasswordPolicy<T>(
        this IRuleBuilderInitial<T, string> builder)
    {
        return builder
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Введите пароль.")
            .Must(password => password.Length >= MinLength)
            .WithMessage($"Пароль должен содержать не менее {MinLength} символов.")
            .Must(password => Encoding.UTF8.GetByteCount(password) <= MaxUtf8Bytes)
            .WithMessage($"Пароль не должен превышать {MaxUtf8Bytes} байт.")
            .Must(password => password.Any(char.IsUpper))
            .WithMessage("Пароль должен содержать хотя бы одну заглавную букву.")
            .Must(password => password.Any(char.IsLower))
            .WithMessage("Пароль должен содержать хотя бы одну строчную букву.")
            .Must(password => password.Any(char.IsDigit))
            .WithMessage("Пароль должен содержать хотя бы одну цифру.")
            .Must(password => !CommonPasswords.Contains(password))
            .WithMessage("Пароль слишком распространён. Выберите другой.");
    }
}

/// <summary>
/// Валидатор <see cref="ResetPasswordCommand"/>.
/// </summary>
public class ResetPasswordCommandValidator : AbstractValidator<ResetPasswordCommand>
{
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
    public ForgotPasswordCommandValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(256);
    }
}
