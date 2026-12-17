using Delobytes.App.Backend.Catalog.Application.Commands.ProductWorkRates;
using FluentAssertions;
using FluentValidation.Results;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.ProductWorkRates;

/// <summary>
/// Tests for UpdateProductWorkRateCommandValidator. Tenant-clock and ordering checks stay in
/// UpdateProductWorkRateCommandHandler and are covered by its handler tests.
/// </summary>
public class UpdateProductWorkRateCommandValidatorTests
{
    private readonly UpdateProductWorkRateCommandValidator _validator = new();

    private static UpdateProductWorkRateCommand BuildValidCommand() => new UpdateProductWorkRateCommand
    {
        Id = Guid.NewGuid(),
        WorkRateId = Guid.NewGuid(),
        AssemblyRatePerDay = 10,
        ValidFrom = new DateOnly(2026, 1, 1),
    };

    private static bool HasErrorFor(ValidationResult result, string propertyName) =>
        result.Errors.Exists(failure => failure.PropertyName == propertyName);

    [Fact]
    public void Validate_ValidCommand_IsValid()
    {
        UpdateProductWorkRateCommand command = BuildValidCommand();

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_EmptyId_IsInvalid()
    {
        UpdateProductWorkRateCommand command = BuildValidCommand();
        command.Id = Guid.Empty;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateProductWorkRateCommand.Id)).Should().BeTrue();
    }

    [Fact]
    public void Validate_EmptyWorkRateId_IsInvalid()
    {
        UpdateProductWorkRateCommand command = BuildValidCommand();
        command.WorkRateId = Guid.Empty;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateProductWorkRateCommand.WorkRateId)).Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_AssemblyRatePerDayNotPositive_IsInvalid(int assemblyRatePerDay)
    {
        UpdateProductWorkRateCommand command = BuildValidCommand();
        command.AssemblyRatePerDay = assemblyRatePerDay;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateProductWorkRateCommand.AssemblyRatePerDay)).Should().BeTrue();
    }

    [Fact]
    public void Validate_DefaultValidFrom_IsInvalid()
    {
        UpdateProductWorkRateCommand command = BuildValidCommand();
        command.ValidFrom = default;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateProductWorkRateCommand.ValidFrom)).Should().BeTrue();
    }
}
