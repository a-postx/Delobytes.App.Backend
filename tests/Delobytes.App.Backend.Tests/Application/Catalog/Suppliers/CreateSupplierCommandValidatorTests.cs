using Delobytes.App.Backend.Catalog.Application.Commands.Suppliers;
using FluentAssertions;
using FluentValidation.Results;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.Suppliers;

/// <summary>
/// Tests for CreateSupplierCommandValidator.
/// </summary>
public class CreateSupplierCommandValidatorTests
{
    private readonly CreateSupplierCommandValidator _validator = new();

    private static CreateSupplierCommand BuildValidCommand() => new CreateSupplierCommand
    {
        Inn = "7743013902",
        Name = "ООО Поставщик",
        Description = "Описание",
        Phone = "+7 495 123-45-67",
        Email = "info@supplier.ru",
    };

    private static bool HasErrorFor(ValidationResult result, string propertyName) =>
        result.Errors.Exists(failure => failure.PropertyName == propertyName);

    [Fact]
    public void Validate_FullyPopulatedCommand_IsValid()
    {
        CreateSupplierCommand command = BuildValidCommand();

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_OptionalFieldsNull_IsValid()
    {
        CreateSupplierCommand command = BuildValidCommand();
        command.Description = null;
        command.Phone = null;
        command.Email = null;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_EmptyInn_IsInvalid(string inn)
    {
        CreateSupplierCommand command = BuildValidCommand();
        command.Inn = inn;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateSupplierCommand.Inn)).Should().BeTrue();
    }

    [Fact]
    public void Validate_InnLongerThanTwelveCharacters_IsInvalid()
    {
        CreateSupplierCommand command = BuildValidCommand();
        command.Inn = new string('7', 13);

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateSupplierCommand.Inn)).Should().BeTrue();
    }

    [Fact]
    public void Validate_InnNotPassingChecksum_IsValidBecauseSupplierInnIsNotStrictlyChecked()
    {
        CreateSupplierCommand command = BuildValidCommand();
        command.Inn = "12345";

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_EmptyName_IsInvalid(string name)
    {
        CreateSupplierCommand command = BuildValidCommand();
        command.Name = name;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateSupplierCommand.Name)).Should().BeTrue();
    }

    [Fact]
    public void Validate_NameLongerThanTwoHundredCharacters_IsInvalid()
    {
        CreateSupplierCommand command = BuildValidCommand();
        command.Name = new string('а', 201);

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateSupplierCommand.Name)).Should().BeTrue();
    }

    [Fact]
    public void Validate_NameOfExactlyTwoHundredCharacters_IsValid()
    {
        CreateSupplierCommand command = BuildValidCommand();
        command.Name = new string('а', 200);

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_DescriptionLongerThanOneThousandCharacters_IsInvalid()
    {
        CreateSupplierCommand command = BuildValidCommand();
        command.Description = new string('а', 1001);

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateSupplierCommand.Description)).Should().BeTrue();
    }

    [Fact]
    public void Validate_PhoneLongerThanFiftyCharacters_IsInvalid()
    {
        CreateSupplierCommand command = BuildValidCommand();
        command.Phone = new string('1', 51);

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateSupplierCommand.Phone)).Should().BeTrue();
    }

    [Fact]
    public void Validate_EmailWithoutAtSign_IsInvalid()
    {
        CreateSupplierCommand command = BuildValidCommand();
        command.Email = "not-an-email";

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateSupplierCommand.Email)).Should().BeTrue();
    }

    [Fact]
    public void Validate_EmailLongerThanTwoHundredCharacters_IsInvalid()
    {
        CreateSupplierCommand command = BuildValidCommand();
        command.Email = new string('a', 190) + "@example.com";

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateSupplierCommand.Email)).Should().BeTrue();
    }

    [Fact]
    public void Validate_EmptyEmailString_IsValidBecauseOptionalFieldIsTreatedAsAbsent()
    {
        CreateSupplierCommand command = BuildValidCommand();
        command.Email = string.Empty;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeTrue();
    }
}
