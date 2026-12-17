using Delobytes.App.Backend.Identity.Application.Commands;
using FluentAssertions;
using FluentValidation.Results;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Identity.Commands;

/// <summary>
/// Tests for CreateTenantCommandValidator.
/// </summary>
public class CreateTenantCommandValidatorTests
{
    private readonly CreateTenantCommandValidator _validator = new();

    private static CreateTenantCommand BuildValidCommand() => new CreateTenantCommand
    {
        UserId = Guid.NewGuid(),
        TenantName = "Мой магазин",
    };

    private static bool HasErrorFor(ValidationResult result, string propertyName) =>
        result.Errors.Exists(failure => failure.PropertyName == propertyName);

    [Fact]
    public void Validate_ValidCommand_IsValid()
    {
        CreateTenantCommand command = BuildValidCommand();

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_EmptyUserId_IsInvalid()
    {
        CreateTenantCommand command = BuildValidCommand();
        command.UserId = Guid.Empty;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateTenantCommand.UserId)).Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_EmptyTenantName_IsInvalid(string tenantName)
    {
        CreateTenantCommand command = BuildValidCommand();
        command.TenantName = tenantName;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateTenantCommand.TenantName)).Should().BeTrue();
    }

    [Fact]
    public void Validate_TenantNameLongerThanTwoHundredCharacters_IsInvalid()
    {
        CreateTenantCommand command = BuildValidCommand();
        command.TenantName = new string('а', 201);

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateTenantCommand.TenantName)).Should().BeTrue();
    }
}
