using Delobytes.App.Backend.Catalog.Application.Commands.WorkRates;
using FluentAssertions;
using FluentValidation.Results;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.WorkRates;

/// <summary>
/// Tests for CreateWorkRateCommandValidator.
/// </summary>
public class CreateWorkRateCommandValidatorTests
{
    private readonly CreateWorkRateCommandValidator _validator = new();

    private static CreateWorkRateCommand BuildValidCommand() => new CreateWorkRateCommand
    {
        Name = "Упаковка",
        DailyWage = 2500m,
        ValidFrom = new DateOnly(2026, 1, 1),
    };

    private static bool HasErrorFor(ValidationResult result, string propertyName) =>
        result.Errors.Exists(failure => failure.PropertyName == propertyName);

    [Fact]
    public void Validate_ValidCommand_IsValid()
    {
        CreateWorkRateCommand command = BuildValidCommand();

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_EmptyName_IsInvalid(string name)
    {
        CreateWorkRateCommand command = BuildValidCommand();
        command.Name = name;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateWorkRateCommand.Name)).Should().BeTrue();
    }

    [Fact]
    public void Validate_NameLongerThanTwoHundredCharacters_IsInvalid()
    {
        CreateWorkRateCommand command = BuildValidCommand();
        command.Name = new string('а', 201);

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateWorkRateCommand.Name)).Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_DailyWageNotPositive_IsInvalid(decimal dailyWage)
    {
        CreateWorkRateCommand command = BuildValidCommand();
        command.DailyWage = dailyWage;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateWorkRateCommand.DailyWage)).Should().BeTrue();
    }

    [Fact]
    public void Validate_DefaultValidFrom_IsInvalid()
    {
        CreateWorkRateCommand command = BuildValidCommand();
        command.ValidFrom = default;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateWorkRateCommand.ValidFrom)).Should().BeTrue();
    }
}
