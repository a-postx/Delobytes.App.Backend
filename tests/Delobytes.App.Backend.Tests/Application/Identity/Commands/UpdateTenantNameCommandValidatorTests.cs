using Delobytes.App.Backend.Identity.Application.Commands;
using FluentAssertions;
using FluentValidation.Results;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Identity.Commands;

/// <summary>
/// Tests for UpdateTenantNameCommandValidator.
/// </summary>
public class UpdateTenantNameCommandValidatorTests
{
    private readonly UpdateTenantNameCommandValidator _validator = new();

    private static UpdateTenantNameCommand BuildValidCommand() => new UpdateTenantNameCommand
    {
        TenantId = Guid.NewGuid(),
        Name = "Мой магазин",
    };

    private static bool HasErrorFor(ValidationResult result, string propertyName) =>
        result.Errors.Exists(failure => failure.PropertyName == propertyName);

    [Fact]
    public void Validate_ValidCommand_IsValid()
    {
        UpdateTenantNameCommand command = BuildValidCommand();

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_EmptyTenantId_IsInvalid()
    {
        UpdateTenantNameCommand command = BuildValidCommand();
        command.TenantId = Guid.Empty;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateTenantNameCommand.TenantId)).Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_EmptyName_IsInvalid(string name)
    {
        UpdateTenantNameCommand command = BuildValidCommand();
        command.Name = name;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateTenantNameCommand.Name)).Should().BeTrue();
    }

    [Fact]
    public void Validate_NameLongerThanTwoHundredCharacters_IsInvalid()
    {
        UpdateTenantNameCommand command = BuildValidCommand();
        command.Name = new string('а', 201);

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateTenantNameCommand.Name)).Should().BeTrue();
    }

    [Fact]
    public void Validate_NameOfExactlyTwoHundredCharacters_IsValid()
    {
        UpdateTenantNameCommand command = BuildValidCommand();
        command.Name = new string('а', 200);

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeTrue();
    }
}
