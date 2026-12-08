using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Integrations.Application.DTOs.Catalog;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Integrations.Application.Queries;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.Queries;

/// <summary>
/// The catalogue is assembled inside Integrations: templates plus the tenant's connection state. No
/// Catalog data is involved, which is what lets the card render before the channel row exists.
/// </summary>
public class GetCatalogQueryHandlerTests
{
    private readonly Mock<ISystemChannelTemplateRepository> _templateRepo = new();
    private readonly Mock<IConnectionRepository> _connectionRepo = new();

    private GetCatalogQueryHandler CreateHandler()
    {
        return new GetCatalogQueryHandler(_templateRepo.Object, _connectionRepo.Object);
    }

    private static SystemChannelTemplate BuildTemplate(string code, string displayName)
    {
        return new SystemChannelTemplate
        {
            Id = Guid.NewGuid(),
            Code = code,
            DisplayName = displayName,
            Description = $"Интеграция с {displayName}",
            ApiBaseUrl = "https://api.example.test",
            ApiVersion = "v1",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private void Setup(System.Collections.Generic.List<SystemChannelTemplate> templates, List<Connection> connections)
    {
        _templateRepo
            .Setup(r => r.GetAllActiveAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(templates);

        _connectionRepo
            .Setup(r => r.GetAllByTenantAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(connections);
    }

    private static Connection BuildConnection(
        SystemChannelTemplate template,
        ConnectionStatus status,
        string apiKey = "abcdefghij4f7a2c",
        string? customerName = "ИП Иванов И. И.",
        DateTimeOffset? createdAt = null)
    {
        return new Connection
        {
            Id = Guid.NewGuid(),
            ChannelId = Guid.NewGuid(),
            SystemChannelTemplateId = template.Id,
            Name = template.DisplayName,
            ApiKey = apiKey,
            Status = status,
            CustomerName = customerName,
            CreatedAt = createdAt ?? DateTimeOffset.UtcNow,
        };
    }

    [Fact]
    public async Task Handle_TemplateWithoutConnection_IsAvailable()
    {
        SystemChannelTemplate template = BuildTemplate("ozon", "Ozon");
        Setup(new List<SystemChannelTemplate> { template }, new List<Connection>());

        GetCatalogResponse response = await CreateHandler().Handle(new GetCatalogQuery(), CancellationToken.None);

        CatalogCardDto card = response.Items.Should().ContainSingle().Subject;
        card.TemplateCode.Should().Be("ozon");
        card.DisplayName.Should().Be("Ozon");
        card.State.Should().Be(CatalogCardState.Available);
        card.ConnectionId.Should().BeNull();
        card.ChannelId.Should().BeNull();
        card.MaskedApiKey.Should().BeNull();
    }

    [Fact]
    public async Task Handle_ActiveConnection_IsConnectedWithMaskedKey()
    {
        SystemChannelTemplate template = BuildTemplate("wildberries", "Wildberries");
        Connection connection = BuildConnection(template, ConnectionStatus.Active);
        Setup(new List<SystemChannelTemplate> { template }, new List<Connection> { connection });

        GetCatalogResponse response = await CreateHandler().Handle(new GetCatalogQuery(), CancellationToken.None);

        CatalogCardDto card = response.Items.Single();
        card.State.Should().Be(CatalogCardState.Connected);
        card.ConnectionId.Should().Be(connection.Id);
        card.ChannelId.Should().Be(connection.ChannelId);
        card.CustomerName.Should().Be("ИП Иванов И. И.");
        card.MaskedApiKey.Should().Be("******4f7a2c");

        card.MaskedApiKey.Should().NotContain(
            "abcdefgh",
            "the first characters of the key must never reach the client");
    }

    [Fact]
    public async Task Handle_ProvisioningConnection_IsReportedSeparately()
    {
        SystemChannelTemplate template = BuildTemplate("yandex.kit", "Яндекс.Кит");
        Connection connection = BuildConnection(template, ConnectionStatus.Provisioning);
        Setup(new List<SystemChannelTemplate> { template }, new List<Connection> { connection });

        GetCatalogResponse response = await CreateHandler().Handle(new GetCatalogQuery(), CancellationToken.None);

        response.Items.Single().State.Should().Be(CatalogCardState.Provisioning);
    }

    [Fact]
    public async Task Handle_InactiveConnection_IsReportedAsInactive()
    {
        SystemChannelTemplate template = BuildTemplate("wildberries", "Wildberries");
        Connection connection = BuildConnection(template, ConnectionStatus.Inactive);
        Setup(new List<SystemChannelTemplate> { template }, new List<Connection> { connection });

        GetCatalogResponse response = await CreateHandler().Handle(new GetCatalogQuery(), CancellationToken.None);

        response.Items.Single().State.Should().Be(CatalogCardState.Inactive);
    }

    [Fact]
    public async Task Handle_FailedConnection_IsReportedAsFailed()
    {
        SystemChannelTemplate template = BuildTemplate("ozon", "Ozon");
        Connection connection = BuildConnection(template, ConnectionStatus.Failed, apiKey: string.Empty);
        Setup(new List<SystemChannelTemplate> { template }, new List<Connection> { connection });

        GetCatalogResponse response = await CreateHandler().Handle(new GetCatalogQuery(), CancellationToken.None);

        CatalogCardDto card = response.Items.Single();
        card.State.Should().Be(CatalogCardState.Failed);
        card.MaskedApiKey.Should().BeNull("the key of a connection whose channel never appeared is not stored");
    }

    [Fact]
    public async Task Handle_CredentialsRejectedConnection_IsReportedSeparatelyFromFailedProvisioning()
    {
        SystemChannelTemplate template = BuildTemplate("ozon", "Ozon");
        Connection connection = BuildConnection(
            template,
            ConnectionStatus.CredentialsRejected,
            apiKey: "expired-key-123456",
            customerName: "ООО Ромашка");

        Setup(new List<SystemChannelTemplate> { template }, new List<Connection> { connection });

        GetCatalogResponse response = await CreateHandler().Handle(new GetCatalogQuery(), CancellationToken.None);

        CatalogCardDto card = response.Items.Single();
        card.State.Should().Be(CatalogCardState.CredentialsRejected);
        card.MaskedApiKey.Should().NotBeNull("the rejected key is kept until the user replaces it");
        card.CustomerName.Should().Be("ООО Ромашка");
    }

    [Fact]
    public async Task Handle_ConnectionWithStoredClientId_ExposesItForPrefill()
    {
        SystemChannelTemplate template = BuildTemplate("ozon", "Ozon");
        Connection connection = BuildConnection(template, ConnectionStatus.CredentialsRejected);
        connection.Settings = "{\"sellerId\":\"123456\"}";

        Setup(new List<SystemChannelTemplate> { template }, new List<Connection> { connection });

        GetCatalogResponse response = await CreateHandler().Handle(new GetCatalogQuery(), CancellationToken.None);

        response.Items.Single().ClientId.Should().Be(
            "123456",
            "the key replacement dialog prefills the cabinet instead of asking for it again");
    }

    [Fact]
    public async Task Handle_LegacyDuplicateConnections_NewestOneIsShown()
    {
        SystemChannelTemplate template = BuildTemplate("ozon", "Ozon");
        DateTimeOffset now = DateTimeOffset.UtcNow;

        Connection older = BuildConnection(
            template,
            ConnectionStatus.Inactive,
            apiKey: "older-key-111111",
            customerName: "Старый ключ",
            createdAt: now.AddDays(-10));

        Connection newer = BuildConnection(
            template,
            ConnectionStatus.Active,
            apiKey: "newer-key-222222",
            customerName: "Новый ключ",
            createdAt: now);

        Setup(
            new List<SystemChannelTemplate> { template },
            new List<Connection> { older, newer });

        GetCatalogResponse response = await CreateHandler().Handle(new GetCatalogQuery(), CancellationToken.None);

        CatalogCardDto card = response.Items.Should().ContainSingle().Subject;
        card.ConnectionId.Should().Be(newer.Id);
        card.CustomerName.Should().Be("Новый ключ");
        card.State.Should().Be(CatalogCardState.Connected);
    }

    [Fact]
    public async Task Handle_ReturnsTemplatesInMarketplaceOrder()
    {
        // Repository order is arbitrary (no ORDER BY in SQL), so the handler has to impose the order:
        // Wildberries, Ozon, Яндекс.Кит, then anything else.
        SystemChannelTemplate yandexKit = BuildTemplate("yandex.kit", "Яндекс.Кит");
        SystemChannelTemplate ozon = BuildTemplate("ozon", "Ozon");
        SystemChannelTemplate wildberries = BuildTemplate("wildberries", "Wildberries");
        SystemChannelTemplate custom = BuildTemplate("sbermegamarket", "Сбермегамаркет");

        Setup(
            new List<SystemChannelTemplate> { yandexKit, custom, ozon, wildberries },
            new List<Connection>());

        GetCatalogResponse response = await CreateHandler().Handle(new GetCatalogQuery(), CancellationToken.None);

        response.Items.Select(c => c.TemplateCode).Should().ContainInOrder(
            "wildberries",
            "ozon",
            "yandex.kit",
            "sbermegamarket");
        response.Items.Should().HaveCount(4, "a card is a marketplace, so every template is always offered");
    }

    [Fact]
    public async Task Handle_LongApiKey_IsMaskedWithFixedWidth()
    {
        SystemChannelTemplate template = BuildTemplate("wildberries", "Wildberries");
        string longKey = new string('a', 200) + "4f7a2c";

        Setup(
            new List<SystemChannelTemplate> { template },
            new List<Connection> { BuildConnection(template, ConnectionStatus.Active, apiKey: longKey) });

        GetCatalogResponse response = await CreateHandler().Handle(new GetCatalogQuery(), CancellationToken.None);

        CatalogCardDto card = response.Items.Single();
        card.MaskedApiKey.Should().Be("******4f7a2c");
        card.MaskedApiKey.Should().HaveLength(
            12,
            "the mask must not disclose the key length or overflow the card");
    }
}
