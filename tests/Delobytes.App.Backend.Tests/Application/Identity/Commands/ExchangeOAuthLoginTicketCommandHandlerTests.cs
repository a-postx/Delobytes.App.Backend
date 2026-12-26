using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Services;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.Testing;
using FluentAssertions;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Identity.Commands;

/// <summary>
/// Tests for ExchangeOAuthLoginTicketCommandHandler.
/// </summary>
public class ExchangeOAuthLoginTicketCommandHandlerTests
{
    private const string RawTicket = "raw-login-ticket";
    private const string BindingToken = "raw-browser-binding";
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);

    private readonly Mock<IOAuthLoginRepository> _loginRepository = new();
    private readonly Mock<IUserRepository> _userRepository = new();
    private readonly Mock<IUserSessionIssuer> _sessionIssuer = new();

    private ExchangeOAuthLoginTicketCommandHandler BuildHandler()
    {
        return new ExchangeOAuthLoginTicketCommandHandler(
            _loginRepository.Object,
            _userRepository.Object,
            _sessionIssuer.Object,
            new FixedTimeProvider(Now));
    }

    private void SetupTicket(OAuthLoginTicket? ticket)
    {
        _loginRepository
            .Setup(repository => repository.ConsumeTicketAsync(
                OAuthPkce.Hash(RawTicket),
                OAuthPkce.Hash(BindingToken),
                Now,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(ticket);
    }

    private static OAuthLoginTicket BuildTicket(Guid userId, string bindingToken = BindingToken)
    {
        return new OAuthLoginTicket
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TicketHash = OAuthPkce.Hash(RawTicket),
            BindingHash = OAuthPkce.Hash(bindingToken),
            CreatedAt = Now,
            ExpiresAt = Now.AddSeconds(60),
            ConsumedAt = Now,
        };
    }

    private static User BuildUser(Guid id, bool isActive = true)
    {
        return new User
        {
            Id = id,
            ExternalId = "google-sub-001",
            IdentityProvider = "GoogleID",
            Email = "ivan@gmail.com",
            NormalizedEmail = "ivan@gmail.com",
            IsActive = isActive,
            CreatedAt = Now,
        };
    }

    [Fact]
    public async Task Handle_ValidTicket_IssuesSessionForTicketUser()
    {
        // Arrange
        Guid userId = Guid.NewGuid();
        User user = BuildUser(userId);
        LoginResponse expected = new LoginResponse
        {
            AccessToken = "jwt-token",
            UserId = userId,
            RequiresTenantSetup = false,
        };

        SetupTicket(BuildTicket(userId));
        _userRepository
            .Setup(repository => repository.FindByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _sessionIssuer
            .Setup(issuer => issuer.IssueAsync(user, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        // Act
        LoginResponse response = await BuildHandler().Handle(
            new ExchangeOAuthLoginTicketCommand { Ticket = RawTicket, BindingToken = BindingToken },
            CancellationToken.None);

        // Assert
        response.Should().BeSameAs(expected);
        _loginRepository.Verify(
            repository => repository.ConsumeTicketAsync(
                OAuthPkce.Hash(RawTicket),
                OAuthPkce.Hash(BindingToken),
                Now,
                It.IsAny<CancellationToken>()),
            Times.Once);
        _userRepository.Verify(
            repository => repository.FindByIdAsync(userId, It.IsAny<CancellationToken>()),
            Times.Once);
        _sessionIssuer.Verify(
            issuer => issuer.IssueAsync(user, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Handle_EmptyTicket_ThrowsTicketInvalidWithoutConsuming(string ticket)
    {
        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => BuildHandler().Handle(
                new ExchangeOAuthLoginTicketCommand { Ticket = ticket, BindingToken = BindingToken },
                CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthTicketInvalid);
        _loginRepository.Verify(
            repository => repository.ConsumeTicketAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        _sessionIssuer.Verify(
            issuer => issuer.IssueAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Handle_EmptyBindingToken_ThrowsTicketInvalidWithoutConsuming(string bindingToken)
    {
        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => BuildHandler().Handle(
                new ExchangeOAuthLoginTicketCommand { Ticket = RawTicket, BindingToken = bindingToken },
                CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthTicketInvalid);
        _loginRepository.Verify(
            repository => repository.ConsumeTicketAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        _sessionIssuer.Verify(
            issuer => issuer.IssueAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_MissingExpiredConsumedOrForeignBrowserTicket_ThrowsTicketInvalid()
    {
        // Arrange
        SetupTicket(null);

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => BuildHandler().Handle(
                new ExchangeOAuthLoginTicketCommand { Ticket = RawTicket, BindingToken = BindingToken },
                CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthTicketInvalid);
        _userRepository.Verify(
            repository => repository.FindByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _sessionIssuer.Verify(
            issuer => issuer.IssueAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_UserMissing_ThrowsTicketInvalid()
    {
        // Arrange
        Guid userId = Guid.NewGuid();
        SetupTicket(BuildTicket(userId));
        _userRepository
            .Setup(repository => repository.FindByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => BuildHandler().Handle(
                new ExchangeOAuthLoginTicketCommand { Ticket = RawTicket, BindingToken = BindingToken },
                CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthTicketInvalid);
        _sessionIssuer.Verify(
            issuer => issuer.IssueAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_InactiveUser_ThrowsAccountDisabled()
    {
        // Arrange
        Guid userId = Guid.NewGuid();
        SetupTicket(BuildTicket(userId));
        _userRepository
            .Setup(repository => repository.FindByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildUser(userId, isActive: false));

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => BuildHandler().Handle(
                new ExchangeOAuthLoginTicketCommand { Ticket = RawTicket, BindingToken = BindingToken },
                CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.AccountDisabled);
        _sessionIssuer.Verify(
            issuer => issuer.IssueAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
