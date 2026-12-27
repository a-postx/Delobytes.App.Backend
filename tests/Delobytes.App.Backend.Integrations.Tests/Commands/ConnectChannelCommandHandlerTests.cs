using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Integrations.Application.Commands;
using Delobytes.App.Backend.Integrations.Application.DTOs.Catalog;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Contracts.Events;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.Commands;

/// <summary>
/// The connection command no longer takes a ChannelId: the identifier is minted here, the channel row
/// is created by Catalog asynchronously, and the response reports the interim Provisioning state.
/// </summary>
public class ConnectChannelCommandHandlerTests
{
    private readonly Mock<ISystemChannelTemplateRepository> _templateRepo = new();
    private readonly Mock<IConnectionRepository> _connectionRepo = new();
    private readonly Mock<IApiKeyValidatorFactory> _validatorFactory = new();
    private readonly Mock<IChannelApiClientFactory> _apiClientFactory = new();
    private readonly Mock<IChannelApiClient> _apiClient = new();
    private readonly Mock<IApiKeyValidator> _validator = new();
    private readonly Mock<IEventPublisher> _eventPublisher = new();
    private readonly Mock<IIntegrationsTransactionFactory> _transactionFactory = new();
    private readonly Mock<IIntegrationsTransaction> _transaction = new();
    private readonly Mock<ITenantEntitlementsProvider> _entitlementsProvider = new();
    private readonly Mock<ITenantContext> _tenantContext = new();

    private Connection? _capturedConnection;

    public ConnectChannelCommandHandlerTests()
    {
        _tenantContext.SetupGet(context => context.TenantId).Returns(Guid.NewGuid());
        _transactionFactory
            .Setup(factory => factory.BeginAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(_transaction.Object);
        _entitlementsProvider
            .Setup(provider => provider.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantEntitlements { Status = TenantSubscriptionStatus.Active, MaxConnections = null });
    }
    private ConnectionProvisioningStartedEvent? _publishedEvent;

    private static SystemChannelTemplate BuildTemplate(string code = "wildberries")
    {
        return new SystemChannelTemplate
        {
            Id = Guid.NewGuid(),
            Code = code,
            DisplayName = code == "ozon" ? "Ozon" : "Wildberries",
            ApiBaseUrl = "https://suppliers-api.wildberries.ru",
            ApiVersion = "v3",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private ConnectChannelCommandHandler CreateHandler()
    {
        return new ConnectChannelCommandHandler(
            _templateRepo.Object,
            _connectionRepo.Object,
            _validatorFactory.Object,
            _apiClientFactory.Object,
            _eventPublisher.Object,
            _transactionFactory.Object,
            _entitlementsProvider.Object,
            _tenantContext.Object,
            TimeProvider.System);
    }

    private static ConnectChannelCommand BuildCommand(string code = "wildberries", Dictionary<string, string>? settings = null)
    {
        return new ConnectChannelCommand
        {
            TemplateCode = code,
            ApiKey = "valid-api-key-1234567890",
            ApiSecret = null,
            Settings = settings,
        };
    }

    private void SetupTemplate(SystemChannelTemplate template)
    {
        _templateRepo
            .Setup(r => r.GetByCodeAsync(template.Code, It.IsAny<CancellationToken>()))
            .ReturnsAsync(template);
    }

    private void SetupValidCredentials()
    {
        _validatorFactory
            .Setup(f => f.Create(It.IsAny<string>()))
            .Returns(_validator.Object);

        _validator
            .Setup(v => v.ValidateAsync(
                It.IsAny<string>(),
                It.IsAny<string?>(),
                It.IsAny<Dictionary<string, string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiKeyValidationResult.Success());
    }

    private void SetupAccountInfo(AccountInfo? accountInfo)
    {
        _apiClientFactory
            .Setup(f => f.Create(It.IsAny<SystemChannelTemplate>()))
            .Returns(_apiClient.Object);

        _apiClient
            .Setup(c => c.GetAccountInfoAsync(
                It.IsAny<Guid?>(),
                It.IsAny<string>(),
                It.IsAny<string?>(),
                It.IsAny<Dictionary<string, string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(accountInfo);
    }

    private void SetupExisting(Connection? connection)
    {
        _connectionRepo
            .Setup(r => r.FindByTemplateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(connection);
    }

    private void CaptureSavedConnection()
    {
        _connectionRepo
            .Setup(r => r.Add(It.IsAny<Connection>()))
            .Callback<Connection>(c => _capturedConnection = c);

        _connectionRepo
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
    }

    private void CapturePublishedEvent()
    {
        _eventPublisher
            .Setup(p => p.PublishAsync(It.IsAny<ConnectionProvisioningStartedEvent>(), It.IsAny<CancellationToken>()))
            .Callback<ConnectionProvisioningStartedEvent, CancellationToken>((e, _) => _publishedEvent = e)
            .Returns(Task.CompletedTask);
    }

    [Fact]
    public async Task Handle_TemplateNotFound_ThrowsChannelTemplateNotFound()
    {
        _templateRepo
            .Setup(r => r.GetByCodeAsync("unknown", It.IsAny<CancellationToken>()))
            .ReturnsAsync((SystemChannelTemplate?)null);

        Func<Task> act = () => CreateHandler().Handle(BuildCommand("unknown"), CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IntegrationsErrorCodes.ChannelTemplateNotFound);
    }

    [Fact]
    public async Task Handle_AlreadyActiveConnection_ThrowsConnectionAlreadyActive()
    {
        SystemChannelTemplate template = BuildTemplate();
        SetupTemplate(template);
        SetupExisting(new Connection
        {
            Id = Guid.NewGuid(),
            ChannelId = Guid.NewGuid(),
            SystemChannelTemplateId = template.Id,
            Name = template.DisplayName,
            ApiKey = "old-key-123456",
            Status = ConnectionStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        Func<Task> act = () => CreateHandler().Handle(BuildCommand(), CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IntegrationsErrorCodes.ConnectionAlreadyActive);
        _validatorFactory.Verify(f => f.Create(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Handle_ConnectionStillProvisioning_ThrowsConnectionAlreadyActive()
    {
        SystemChannelTemplate template = BuildTemplate();
        SetupTemplate(template);
        SetupExisting(new Connection
        {
            Id = Guid.NewGuid(),
            ChannelId = Guid.NewGuid(),
            SystemChannelTemplateId = template.Id,
            Name = template.DisplayName,
            ApiKey = "old-key-123456",
            Status = ConnectionStatus.Provisioning,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        Func<Task> act = () => CreateHandler().Handle(BuildCommand(), CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IntegrationsErrorCodes.ConnectionAlreadyActive);
    }

    [Fact]
    public async Task Handle_ApiKeyRejected_ThrowsApiKeyValidationFailed()
    {
        SystemChannelTemplate template = BuildTemplate();
        SetupTemplate(template);
        SetupExisting(null);

        _validatorFactory
            .Setup(f => f.Create("wildberries"))
            .Returns(_validator.Object);

        _validator
            .Setup(v => v.ValidateAsync(
                It.IsAny<string>(),
                It.IsAny<string?>(),
                It.IsAny<Dictionary<string, string>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiKeyValidationResult.Failure("Key rejected by the marketplace."));

        Func<Task> act = () => CreateHandler().Handle(BuildCommand(), CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IntegrationsErrorCodes.ApiKeyValidationFailed);
        _connectionRepo.Verify(r => r.Add(It.IsAny<Connection>()), Times.Never);
    }

    [Fact]
    public async Task Handle_NewConnection_MintsChannelIdAndReturnsProvisioning()
    {
        SystemChannelTemplate template = BuildTemplate();
        SetupTemplate(template);
        SetupExisting(null);
        SetupValidCredentials();
        SetupAccountInfo(null);
        CaptureSavedConnection();
        CapturePublishedEvent();

        ConnectChannelResponse response = await CreateHandler().Handle(BuildCommand(), CancellationToken.None);

        response.ConnectionId.Should().NotBeEmpty();
        response.ChannelId.Should().NotBeEmpty("the channel identifier is minted before the channel exists");
        response.State.Should().Be(CatalogCardState.Provisioning);

        _capturedConnection.Should().NotBeNull();
        _capturedConnection!.Status.Should().Be(ConnectionStatus.Provisioning);
        _capturedConnection.ChannelId.Should().Be(response.ChannelId);
        _capturedConnection.SystemChannelTemplateId.Should().Be(template.Id);
        _capturedConnection.ApiKey.Should().Be("valid-api-key-1234567890");

        _publishedEvent.Should().NotBeNull();
        _publishedEvent!.ConnectionId.Should().Be(response.ConnectionId);
        _publishedEvent.ChannelId.Should().Be(response.ChannelId);
        _publishedEvent.SystemChannelTemplateId.Should().Be(template.Id);
        _publishedEvent.TemplateCode.Should().Be("wildberries");
        _publishedEvent.ChannelName.Should().Be(template.DisplayName);
    }

    [Fact]
    public async Task Handle_PausedConnection_IsReusedWithItsChannelId()
    {
        SystemChannelTemplate template = BuildTemplate();
        Guid existingChannelId = Guid.NewGuid();

        Connection existing = new Connection
        {
            Id = Guid.NewGuid(),
            ChannelId = existingChannelId,
            SystemChannelTemplateId = template.Id,
            Name = template.DisplayName,
            ApiKey = "expired-key-000000",
            Status = ConnectionStatus.Inactive,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        SetupTemplate(template);
        SetupExisting(existing);
        SetupValidCredentials();
        SetupAccountInfo(null);
        CapturePublishedEvent();

        ConnectChannelResponse response = await CreateHandler().Handle(BuildCommand(), CancellationToken.None);

        response.ChannelId.Should().Be(existingChannelId, "the channel already exists and must not be duplicated");
        _connectionRepo.Verify(r => r.Add(It.IsAny<Connection>()), Times.Never);

        existing.Status.Should().Be(ConnectionStatus.Provisioning);
        existing.ApiKey.Should().Be("valid-api-key-1234567890", "reconnecting replaces the expired key");

        _publishedEvent.Should().NotBeNull();
        _publishedEvent!.ChannelId.Should().Be(existingChannelId);
    }

    [Fact]
    public async Task Handle_RejectedConnection_ForgetsTheOldKeyRejections()
    {
        SystemChannelTemplate template = BuildTemplate();
        Guid existingChannelId = Guid.NewGuid();

        Connection existing = new Connection
        {
            Id = Guid.NewGuid(),
            ChannelId = existingChannelId,
            SystemChannelTemplateId = template.Id,
            Name = template.DisplayName,
            ApiKey = "expired-key-000000",
            Status = ConnectionStatus.CredentialsRejected,
            ConsecutiveCredentialRejections = 2,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        SetupTemplate(template);
        SetupExisting(existing);
        SetupValidCredentials();
        SetupAccountInfo(null);
        CapturePublishedEvent();

        await CreateHandler().Handle(BuildCommand(), CancellationToken.None);

        existing.Status.Should().Be(ConnectionStatus.Provisioning);
        existing.ConsecutiveCredentialRejections.Should().Be(
            0,
            "answers about the replaced key say nothing about the new one");
    }

    [Fact]
    public async Task Handle_FailedConnection_IsReusedAndReProvisioned()
    {
        SystemChannelTemplate template = BuildTemplate();
        Guid existingChannelId = Guid.NewGuid();

        Connection existing = new Connection
        {
            Id = Guid.NewGuid(),
            ChannelId = existingChannelId,
            SystemChannelTemplateId = template.Id,
            Name = template.DisplayName,
            ApiKey = string.Empty,
            Status = ConnectionStatus.Failed,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        SetupTemplate(template);
        SetupExisting(existing);
        SetupValidCredentials();
        SetupAccountInfo(null);
        CapturePublishedEvent();

        await CreateHandler().Handle(BuildCommand(), CancellationToken.None);

        existing.Status.Should().Be(ConnectionStatus.Provisioning);
        _publishedEvent.Should().NotBeNull();
    }

    [Fact]
    public async Task Handle_WithSettings_SerializesSettingsToJson()
    {
        SystemChannelTemplate template = BuildTemplate("ozon");
        SetupTemplate(template);
        SetupExisting(null);
        SetupValidCredentials();
        SetupAccountInfo(null);
        CaptureSavedConnection();
        CapturePublishedEvent();

        Dictionary<string, string> settings = new Dictionary<string, string>
        {
            ["sellerId"] = "99999",
            ["warehouseId"] = "11111",
        };

        await CreateHandler().Handle(BuildCommand("ozon", settings), CancellationToken.None);

        _capturedConnection.Should().NotBeNull();
        _capturedConnection!.Settings.Should().NotBeNullOrEmpty();
        _capturedConnection.Settings.Should().Contain("sellerId");
        _capturedConnection.Settings.Should().Contain("99999");
    }

    [Fact]
    public async Task Handle_WithAccountInfo_PopulatesCustomerFields()
    {
        SystemChannelTemplate template = BuildTemplate();
        SetupTemplate(template);
        SetupExisting(null);
        SetupValidCredentials();
        SetupAccountInfo(new AccountInfo
        {
            CustomerName = "My Store",
            LegalName = "LLC MyCompany",
            Inn = "1234567890",
        });
        CaptureSavedConnection();
        CapturePublishedEvent();

        await CreateHandler().Handle(BuildCommand(), CancellationToken.None);

        _capturedConnection.Should().NotBeNull();
        _capturedConnection!.CustomerName.Should().Be("My Store");
        _capturedConnection.CustomerLegalName.Should().Be("LLC MyCompany");
        _capturedConnection.CustomerInn.Should().Be("1234567890");
    }

    [Fact]
    public async Task Handle_AsksForAccountInfoWithoutConnectionId()
    {
        // No connection is persisted yet at that point, so the auth handler relies on the raw API key.
        SystemChannelTemplate template = BuildTemplate();
        SetupTemplate(template);
        SetupExisting(null);
        SetupValidCredentials();
        SetupAccountInfo(null);
        CaptureSavedConnection();
        CapturePublishedEvent();

        await CreateHandler().Handle(BuildCommand(), CancellationToken.None);

        _apiClient.Verify(
            c => c.GetAccountInfoAsync(
                null,
                It.IsAny<string>(),
                It.IsAny<string?>(),
                It.IsAny<Dictionary<string, string>?>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_ReconnectWithoutSettings_ReusesStoredClientId()
    {
        SystemChannelTemplate template = BuildTemplate("ozon");

        Connection existing = new Connection
        {
            Id = Guid.NewGuid(),
            ChannelId = Guid.NewGuid(),
            SystemChannelTemplateId = template.Id,
            Name = template.DisplayName,
            ApiKey = "expired-key-000000",
            Status = ConnectionStatus.CredentialsRejected,
            Settings = "{\"sellerId\":\"123456\"}",
            CustomerName = "ООО Ромашка",
            CustomerInn = "7701234567",
            CreatedAt = DateTimeOffset.UtcNow,
        };

        SetupTemplate(template);
        SetupExisting(existing);
        SetupValidCredentials();
        SetupAccountInfo(new AccountInfo { CustomerName = "ООО Ромашка", Inn = "7701234567" });
        CaptureSavedConnection();
        CapturePublishedEvent();

        await CreateHandler().Handle(BuildCommand("ozon"), CancellationToken.None);

        _validator.Verify(
            v => v.ValidateAsync(
                "valid-api-key-1234567890",
                null,
                It.Is<Dictionary<string, string>?>(s => s != null && s["sellerId"] == "123456"),
                It.IsAny<CancellationToken>()),
            Times.Once,
            "the key is checked against the Client ID already stored for the connection");

        existing.Settings.Should().Contain(
            "123456",
            "a key-only request must not wipe the stored Client ID");
    }

    [Fact]
    public async Task Handle_KeyFromAnotherSeller_IsRejected()
    {
        SystemChannelTemplate template = BuildTemplate("ozon");

        Connection existing = new Connection
        {
            Id = Guid.NewGuid(),
            ChannelId = Guid.NewGuid(),
            SystemChannelTemplateId = template.Id,
            Name = template.DisplayName,
            ApiKey = "expired-key-000000",
            Status = ConnectionStatus.CredentialsRejected,
            Settings = "{\"sellerId\":\"123456\"}",
            CustomerName = "ООО Ромашка",
            CustomerInn = "7701234567",
            CreatedAt = DateTimeOffset.UtcNow,
        };

        SetupTemplate(template);
        SetupExisting(existing);
        SetupValidCredentials();
        SetupAccountInfo(new AccountInfo { CustomerName = "ООО Лютик", Inn = "7809876543" });
        CaptureSavedConnection();
        CapturePublishedEvent();

        Func<Task> act = () => CreateHandler().Handle(
            BuildCommand("ozon", new Dictionary<string, string> { ["sellerId"] = "654321" }),
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IntegrationsErrorCodes.ApiKeyValidationFailed);
        exception.Message.Should().Contain("другого кабинета");

        existing.Status.Should().Be(
            ConnectionStatus.CredentialsRejected,
            "a rejected replacement must leave the connection as it was");
        _connectionRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_AnotherCabinetOfTheSameSeller_IsAccepted()
    {
        SystemChannelTemplate template = BuildTemplate("ozon");

        Connection existing = new Connection
        {
            Id = Guid.NewGuid(),
            ChannelId = Guid.NewGuid(),
            SystemChannelTemplateId = template.Id,
            Name = template.DisplayName,
            ApiKey = "expired-key-000000",
            Status = ConnectionStatus.CredentialsRejected,
            Settings = "{\"sellerId\":\"123456\"}",
            CustomerName = "ООО Ромашка",
            CustomerInn = "7701234567",
            CreatedAt = DateTimeOffset.UtcNow,
        };

        SetupTemplate(template);
        SetupExisting(existing);
        SetupValidCredentials();
        SetupAccountInfo(new AccountInfo { CustomerName = "ООО Ромашка", Inn = "7701234567" });
        CaptureSavedConnection();
        CapturePublishedEvent();

        await CreateHandler().Handle(
            BuildCommand("ozon", new Dictionary<string, string> { ["sellerId"] = "654321" }),
            CancellationToken.None);

        existing.Settings.Should().Contain(
            "654321",
            "one legal entity may hold several cabinets, so a matching INN is enough to rebind");
    }

    [Fact]
    public async Task Handle_ConnectionLimitReached_RejectsNewConnectionAndRollsBack()
    {
        SystemChannelTemplate template = BuildTemplate();
        SetupTemplate(template);
        SetupExisting(null);
        SetupValidCredentials();
        SetupAccountInfo(null);
        _entitlementsProvider
            .Setup(provider => provider.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantEntitlements { Status = TenantSubscriptionStatus.Active, MaxConnections = 1 });
        _connectionRepo
            .Setup(repository => repository.CountConnectedAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        Func<Task> act = () => CreateHandler().Handle(BuildCommand(), CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IntegrationsErrorCodes.ConnectionLimitReached);
        _connectionRepo.Verify(
            repository => repository.LockConnectionQuotaAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Once);
        _connectionRepo.Verify(repository => repository.Add(It.IsAny<Connection>()), Times.Never);
        _connectionRepo.Verify(repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _transaction.Verify(transaction => transaction.RollbackAsync(It.IsAny<CancellationToken>()), Times.Once);
        _transaction.Verify(transaction => transaction.CommitAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_ReconnectingCountedConnectionAtLimit_IsAllowed()
    {
        SystemChannelTemplate template = BuildTemplate();
        Connection existing = new Connection
        {
            Id = Guid.NewGuid(),
            ChannelId = Guid.NewGuid(),
            SystemChannelTemplateId = template.Id,
            Name = template.DisplayName,
            ApiKey = "expired-key-000000",
            Status = ConnectionStatus.Inactive,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        SetupTemplate(template);
        SetupExisting(existing);
        SetupValidCredentials();
        SetupAccountInfo(null);
        CaptureSavedConnection();
        CapturePublishedEvent();
        _entitlementsProvider
            .Setup(provider => provider.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantEntitlements { Status = TenantSubscriptionStatus.Active, MaxConnections = 1 });
        _connectionRepo
            .Setup(repository => repository.CountConnectedAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("existing counted connection must not consume a new slot"));

        await CreateHandler().Handle(BuildCommand(), CancellationToken.None);

        existing.Status.Should().Be(ConnectionStatus.Provisioning);
        _connectionRepo.Verify(
            repository => repository.CountConnectedAsync(It.IsAny<CancellationToken>()),
            Times.Never);
        _transaction.Verify(transaction => transaction.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
