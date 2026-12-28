using Delobytes.App.Backend.Identity.Application.Commands;
using FluentAssertions;
using FluentValidation.Results;

namespace Delobytes.App.Backend.Tests.Application.Identity.LegalEntity;

public class UpdateTenantLegalEntityCommandValidatorTests
{
    private readonly UpdateTenantLegalEntityCommandValidator _validator = new();

    private static UpdateTenantLegalEntityCommand BuildValidOrganizationCommand() => new()
    {
        TenantId = Guid.NewGuid(),
        LegalName = "ООО «Ромашка»",
        Inn = "7712345671",
        Kpp = "770101001",
        Ogrn = "1027700132195",
        LegalAddress = "Москва",
    };

    private static UpdateTenantLegalEntityCommand BuildValidIndividualCommand() => new()
    {
        TenantId = Guid.NewGuid(),
        LegalName = "ИП Иванов И.И.",
        Inn = "771234567859",
        Ogrnip = "304500116000157",
        LegalAddress = "Самара",
    };

    private static bool HasErrorFor(ValidationResult result, string propertyName) =>
        result.Errors.Exists(failure => failure.PropertyName == propertyName);

    [Fact]
    public void Validate_FullyPopulatedOrganization_IsValid()
    {
        ValidationResult result = _validator.Validate(BuildValidOrganizationCommand());

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_FullyPopulatedIndividual_IsValid()
    {
        ValidationResult result = _validator.Validate(BuildValidIndividualCommand());

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_EmptyTenantId_IsInvalid()
    {
        UpdateTenantLegalEntityCommand command = BuildValidOrganizationCommand();
        command.TenantId = Guid.Empty;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateTenantLegalEntityCommand.TenantId)).Should().BeTrue();
    }

    [Fact]
    public void Validate_CommandWithOnlyTenantId_IsInvalidBecauseRequisitesAreIncomplete()
    {
        UpdateTenantLegalEntityCommand command = new()
        {
            TenantId = Guid.NewGuid(),
        };

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateTenantLegalEntityCommand.LegalName)).Should().BeTrue();
        HasErrorFor(result, nameof(UpdateTenantLegalEntityCommand.Inn)).Should().BeTrue();
        HasErrorFor(result, nameof(UpdateTenantLegalEntityCommand.LegalAddress)).Should().BeTrue();
    }

    [Fact]
    public void Validate_OrganizationWithoutKppOrOgrn_IsInvalid()
    {
        UpdateTenantLegalEntityCommand command = BuildValidOrganizationCommand();
        command.Kpp = null;
        command.Ogrn = null;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateTenantLegalEntityCommand.Kpp)).Should().BeTrue();
        HasErrorFor(result, nameof(UpdateTenantLegalEntityCommand.Ogrn)).Should().BeTrue();
    }

    [Fact]
    public void Validate_OrganizationWithOgrnip_IsInvalid()
    {
        UpdateTenantLegalEntityCommand command = BuildValidOrganizationCommand();
        command.Ogrnip = "304500116000157";

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateTenantLegalEntityCommand.Ogrnip)).Should().BeTrue();
    }

    [Fact]
    public void Validate_IndividualWithKppOrOgrn_IsInvalid()
    {
        UpdateTenantLegalEntityCommand command = BuildValidIndividualCommand();
        command.Kpp = "770101001";
        command.Ogrn = "1027700132195";

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateTenantLegalEntityCommand.Kpp)).Should().BeTrue();
        HasErrorFor(result, nameof(UpdateTenantLegalEntityCommand.Ogrn)).Should().BeTrue();
    }

    [Fact]
    public void Validate_IndividualWithoutOgrnip_IsInvalid()
    {
        UpdateTenantLegalEntityCommand command = BuildValidIndividualCommand();
        command.Ogrnip = null;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateTenantLegalEntityCommand.Ogrnip)).Should().BeTrue();
    }

    [Theory]
    [InlineData("7712345671")]
    [InlineData("771234567859")]
    public void Validate_ValidTenOrTwelveDigitInn_IsValid(string inn)
    {
        UpdateTenantLegalEntityCommand command = inn.Length == 10
            ? BuildValidOrganizationCommand()
            : BuildValidIndividualCommand();
        command.Inn = inn;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("7712345678")]
    [InlineData("771234567890")]
    [InlineData("771234567")]
    [InlineData("77123456785")]
    [InlineData("77123456785a")]
    [InlineData("7712345678590")]
    [InlineData("")]
    public void Validate_InvalidInn_IsInvalid(string inn)
    {
        UpdateTenantLegalEntityCommand command = BuildValidOrganizationCommand();
        command.Inn = inn;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateTenantLegalEntityCommand.Inn)).Should().BeTrue();
    }

    [Fact]
    public void Validate_NullLegalNameAndAddressAndInn_IsInvalid()
    {
        UpdateTenantLegalEntityCommand command = BuildValidOrganizationCommand();
        command.Inn = null;
        command.LegalName = null;
        command.LegalAddress = null;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateTenantLegalEntityCommand.LegalName)).Should().BeTrue();
        HasErrorFor(result, nameof(UpdateTenantLegalEntityCommand.LegalAddress)).Should().BeTrue();
        HasErrorFor(result, nameof(UpdateTenantLegalEntityCommand.Inn)).Should().BeTrue();
    }

    [Fact]
    public void Validate_LegalNameLongerThanFiveHundredCharacters_IsInvalid()
    {
        UpdateTenantLegalEntityCommand command = BuildValidOrganizationCommand();
        command.LegalName = new string('а', 501);

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(UpdateTenantLegalEntityCommand.LegalName)).Should().BeTrue();
    }

    [Fact]
    public void Validate_LegalNameOfExactlyFiveHundredCharacters_IsValid()
    {
        UpdateTenantLegalEntityCommand command = BuildValidOrganizationCommand();
        command.LegalName = new string('а', 500);

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeTrue();
    }
}
