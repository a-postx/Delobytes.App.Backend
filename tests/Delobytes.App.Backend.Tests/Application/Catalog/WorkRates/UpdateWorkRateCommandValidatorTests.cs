using Delobytes.App.Backend.Catalog.Application.Commands.WorkRates;
using FluentAssertions;
using FluentValidation.Results;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.WorkRates;

/// <summary>
/// Tests for UpdateWorkRateCommandValidator.
/// </summary>
public class UpdateWorkRateCommandValidatorTests
{
    private readonly UpdateWorkRateCommandValidator _validator = new();

    private static UpdateWorkRateCommand BuildValidCommand() => new UpdateWorkRateCommand
    {
        Id = Guid.NewGuid(),
        Name = "Упаковка",
        IsActive = true,
    };

    private static bool HasErrorFor(ValidationResult result, string propertyName) =>
        result.Errors.Exists(failure => failure.PropertyName == propertyName);

    [Fact]
    public void Validate_ValidCommand_IsValid()
    {
        UpdateWorkRateCommand command = BuildValidCommand();

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_EmptyId_IsInvalid()
    {
        UpdateWorkRateCommand command = BuildValidCommand();
        command.Id = Guid.Empty;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateWorkRateCommand.Id)).Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_EmptyName_IsInvalid(string name)
    {
        UpdateWorkRateCommand command = BuildValidCommand();
        command.Name = name;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateWorkRateCommand.Name)).Should().BeTrue();
    }

    [Fact]
    public void Validate_NameLongerThanTwoHundredCharacters_IsInvalid()
    {
        UpdateWorkRateCommand command = BuildValidCommand();
        command.Name = new string('а', 201);

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateWorkRateCommand.Name)).Should().BeTrue();
    }
}
