using Delobytes.App.Backend.Catalog.Application.Commands.WorkRates;
using FluentAssertions;
using FluentValidation.Results;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.WorkRates;

/// <summary>
/// Tests for CreateWorkRateVersionCommandValidator.
/// </summary>
public class CreateWorkRateVersionCommandValidatorTests
{
    private readonly CreateWorkRateVersionCommandValidator _validator = new();

    private static CreateWorkRateVersionCommand BuildValidCommand() => new CreateWorkRateVersionCommand
    {
        WorkRateId = Guid.NewGuid(),
        DailyWage = 2500m,
        ValidFrom = new DateOnly(2026, 1, 1),
    };

    private static bool HasErrorFor(ValidationResult result, string propertyName) =>
        result.Errors.Exists(failure => failure.PropertyName == propertyName);

    [Fact]
    public void Validate_ValidCommand_IsValid()
    {
        CreateWorkRateVersionCommand command = BuildValidCommand();

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_EmptyWorkRateId_IsInvalid()
    {
        CreateWorkRateVersionCommand command = BuildValidCommand();
        command.WorkRateId = Guid.Empty;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateWorkRateVersionCommand.WorkRateId)).Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_DailyWageNotPositive_IsInvalid(decimal dailyWage)
    {
        CreateWorkRateVersionCommand command = BuildValidCommand();
        command.DailyWage = dailyWage;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateWorkRateVersionCommand.DailyWage)).Should().BeTrue();
    }

    [Fact]
    public void Validate_DefaultValidFrom_IsInvalid()
    {
        CreateWorkRateVersionCommand command = BuildValidCommand();
        command.ValidFrom = default;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateWorkRateVersionCommand.ValidFrom)).Should().BeTrue();
    }
}
