using Delobytes.App.Backend.Identity.Application.Commands;
using FluentValidation.Results;

namespace Delobytes.App.Backend.Tests.Application.Identity.Commands;

/// <summary>
/// Tests for the shared password policy applied by register, reset and change-password validators.
/// </summary>
public class PasswordPolicyValidatorTests
{
    private readonly RegisterCommandValidator _registerValidator = new();
    private readonly ResetPasswordCommandValidator _resetValidator = new();
    private readonly ChangePasswordCommandValidator _changeValidator = new();

    [Theory]
    [InlineData("StrongPass12")]
    [InlineData("StrongPass123!")]
    [InlineData("ПарольНадёжный1")]
    public void Validate_CompliantPassword_PassesEveryValidator(string password)
    {
        // Act
        ValidationResult register = ValidateRegister(password);
        ValidationResult reset = ValidateReset(password);
        ValidationResult change = ValidateChange(password);

        // Assert
        Assert.True(register.IsValid);
        Assert.True(reset.IsValid);
        Assert.True(change.IsValid);
    }

    [Theory]
    [InlineData("", "Введите пароль.")]
    [InlineData("   ", "Введите пароль.")]
    [InlineData("StrongPas1!", "Пароль должен содержать не менее 12 символов.")]
    [InlineData("strongpass123", "Пароль должен содержать хотя бы одну заглавную букву.")]
    [InlineData("STRONGPASS123", "Пароль должен содержать хотя бы одну строчную букву.")]
    [InlineData("StrongPassword!", "Пароль должен содержать хотя бы одну цифру.")]
    [InlineData("Password1234", "Пароль слишком распространён. Выберите другой.")]
    public void Validate_NonCompliantPassword_FailsEveryValidatorWithSameMessage(string password, string expectedMessage)
    {
        // Act
        (ValidationResult Result, string PropertyName)[] results =
        {
            (ValidateRegister(password), nameof(RegisterCommand.Password)),
            (ValidateReset(password), nameof(ResetPasswordCommand.NewPassword)),
            (ValidateChange(password), nameof(ChangePasswordCommand.NewPassword)),
        };

        // Assert
        foreach ((ValidationResult result, string propertyName) in results)
        {
            Assert.False(result.IsValid);
            ValidationFailure failure = Assert.Single(result.Errors);
            Assert.Equal(propertyName, failure.PropertyName);
            Assert.Equal(expectedMessage, failure.ErrorMessage);
        }
    }

    [Fact]
    public void Validate_PasswordLongerThanBcryptLimitInBytes_FailsWithLengthMessage()
    {
        // Arrange: 37 Cyrillic characters fit the character limit but take 73 UTF-8 bytes.
        string password = "Аа1" + new string('а', 34);

        // Act
        ValidationResult result = ValidateRegister(password);

        // Assert
        Assert.False(result.IsValid);
        ValidationFailure failure = Assert.Single(result.Errors);
        Assert.Equal("Пароль не должен превышать 72 байт.", failure.ErrorMessage);
    }

    [Fact]
    public void Validate_PasswordWithSeventyThreeAsciiCharacters_FailsWithLengthMessage()
    {
        // Arrange
        string password = "Aa1" + new string('x', 70);

        // Act
        ValidationResult result = ValidateReset(password);

        // Assert
        Assert.False(result.IsValid);
        ValidationFailure failure = Assert.Single(result.Errors);
        Assert.Equal("Пароль не должен превышать 72 байт.", failure.ErrorMessage);
    }

    private ValidationResult ValidateRegister(string password)
    {
        return _registerValidator.Validate(new RegisterCommand
        {
            Email = "user@example.com",
            Password = password,
        });
    }

    private ValidationResult ValidateReset(string password)
    {
        return _resetValidator.Validate(new ResetPasswordCommand
        {
            Token = "raw-token",
            NewPassword = password,
        });
    }

    private ValidationResult ValidateChange(string password)
    {
        return _changeValidator.Validate(new ChangePasswordCommand
        {
            UserId = Guid.NewGuid(),
            CurrentPassword = "old-password",
            NewPassword = password,
        });
    }
}
