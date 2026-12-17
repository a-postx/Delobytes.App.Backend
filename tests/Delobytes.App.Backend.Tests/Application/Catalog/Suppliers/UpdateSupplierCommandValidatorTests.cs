using Delobytes.App.Backend.Catalog.Application.Commands.Suppliers;
using FluentAssertions;
using FluentValidation.Results;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.Suppliers;

/// <summary>
/// Tests for UpdateSupplierCommandValidator.
/// </summary>
public class UpdateSupplierCommandValidatorTests
{
    private readonly UpdateSupplierCommandValidator _validator = new();

    private static UpdateSupplierCommand BuildValidCommand() => new UpdateSupplierCommand
    {
        Id = Guid.NewGuid(),
        Inn = "7743013902",
        Name = "ООО Поставщик",
        Description = "Описание",
        Phone = "+7 495 123-45-67",
        Email = "info@supplier.ru",
        IsActive = true,
    };

    private static bool HasErrorFor(ValidationResult result, string propertyName) =>
        result.Errors.Exists(failure => failure.PropertyName == propertyName);

    [Fact]
    public void Validate_FullyPopulatedCommand_IsValid()
    {
        UpdateSupplierCommand command = BuildValidCommand();

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_EmptyId_IsInvalid()
    {
        UpdateSupplierCommand command = BuildValidCommand();
        command.Id = Guid.Empty;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateSupplierCommand.Id)).Should().BeTrue();
    }

    [Fact]
    public void Validate_EmptyInn_IsInvalid()
    {
        UpdateSupplierCommand command = BuildValidCommand();
        command.Inn = string.Empty;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateSupplierCommand.Inn)).Should().BeTrue();
    }

    [Fact]
    public void Validate_InnLongerThanTwelveCharacters_IsInvalid()
    {
        UpdateSupplierCommand command = BuildValidCommand();
        command.Inn = new string('7', 13);

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateSupplierCommand.Inn)).Should().BeTrue();
    }

    [Fact]
    public void Validate_EmptyName_IsInvalid()
    {
        UpdateSupplierCommand command = BuildValidCommand();
        command.Name = "   ";

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateSupplierCommand.Name)).Should().BeTrue();
    }

    [Fact]
    public void Validate_NameLongerThanTwoHundredCharacters_IsInvalid()
    {
        UpdateSupplierCommand command = BuildValidCommand();
        command.Name = new string('а', 201);

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateSupplierCommand.Name)).Should().BeTrue();
    }

    [Fact]
    public void Validate_DescriptionLongerThanOneThousandCharacters_IsInvalid()
    {
        UpdateSupplierCommand command = BuildValidCommand();
        command.Description = new string('а', 1001);

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateSupplierCommand.Description)).Should().BeTrue();
    }

    [Fact]
    public void Validate_PhoneLongerThanFiftyCharacters_IsInvalid()
    {
        UpdateSupplierCommand command = BuildValidCommand();
        command.Phone = new string('1', 51);

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateSupplierCommand.Phone)).Should().BeTrue();
    }

    [Fact]
    public void Validate_EmailWithoutAtSign_IsInvalid()
    {
        UpdateSupplierCommand command = BuildValidCommand();
        command.Email = "not-an-email";

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateSupplierCommand.Email)).Should().BeTrue();
    }

    [Fact]
    public void Validate_NullOptionalFields_IsValid()
    {
        UpdateSupplierCommand command = BuildValidCommand();
        command.Description = null;
        command.Phone = null;
        command.Email = null;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeTrue();
    }
}
