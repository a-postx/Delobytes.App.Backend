using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Identity.Application.Commands;
using FluentAssertions;
using FluentValidation.Results;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Identity.Commands;

/// <summary>
/// Tests for CreateInvitationCommandValidator.
/// </summary>
public class CreateInvitationCommandValidatorTests
{
    private readonly CreateInvitationCommandValidator _validator = new();

    private static CreateInvitationCommand BuildValidCommand() => new CreateInvitationCommand
    {
        TenantId = Guid.NewGuid(),
        Email = "invitee@example.com",
        Role = Role.Manager,
        InvitedByUserId = Guid.NewGuid(),
    };

    private static bool HasErrorFor(ValidationResult result, string propertyName) =>
        result.Errors.Exists(failure => failure.PropertyName == propertyName);

    [Fact]
    public void Validate_ValidCommand_IsValid()
    {
        CreateInvitationCommand command = BuildValidCommand();

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_EmptyTenantId_IsInvalid()
    {
        CreateInvitationCommand command = BuildValidCommand();
        command.TenantId = Guid.Empty;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateInvitationCommand.TenantId)).Should().BeTrue();
    }

    [Fact]
    public void Validate_EmptyInvitedByUserId_IsInvalid()
    {
        CreateInvitationCommand command = BuildValidCommand();
        command.InvitedByUserId = Guid.Empty;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateInvitationCommand.InvitedByUserId)).Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-email")]
    public void Validate_InvalidEmail_IsInvalid(string email)
    {
        CreateInvitationCommand command = BuildValidCommand();
        command.Email = email;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateInvitationCommand.Email)).Should().BeTrue();
    }

    [Fact]
    public void Validate_EmailLongerThanTwoHundredFiftySixCharacters_IsInvalid()
    {
        CreateInvitationCommand command = BuildValidCommand();
        command.Email = new string('a', 250) + "@example.com";

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateInvitationCommand.Email)).Should().BeTrue();
    }

    [Fact]
    public void Validate_RoleOutsideEnum_IsInvalid()
    {
        CreateInvitationCommand command = BuildValidCommand();
        command.Role = (Role)999;

        ValidationResult result = _validator.Validate(command);

        result.IsValid.Should().BeFalse();
        HasErrorFor(result, nameof(CreateInvitationCommand.Role)).Should().BeTrue();
    }
}
