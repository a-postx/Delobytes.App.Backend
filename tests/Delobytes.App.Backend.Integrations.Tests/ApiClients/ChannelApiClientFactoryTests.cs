using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Application.Options;
using Delobytes.App.Backend.Integrations.Application.SalesChannels;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Ozon;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.YandexKit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using RichardSzalay.MockHttp;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.ApiClients;

public class ChannelApiClientFactoryTests
{
    private static SystemChannelTemplate BuildTemplate(string code, string? apiBaseUrl = "https://example.com")
    {
        return new SystemChannelTemplate
        {
            Id = Guid.NewGuid(),
            Code = code,
            DisplayName = code,
            ApiBaseUrl = apiBaseUrl!,
            ApiVersion = "v1",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    /// <summary>
    /// Собирает контейнер с реальными клиентами и заглушкой HTTP,
    /// обращений к сети при этом не происходит.
    /// </summary>
    private static ServiceProvider BuildProvider(MockHttpMessageHandler mockHttp)
    {
        HttpClient httpClient = mockHttp.ToHttpClient();

        Mock<IHttpClientFactory> factory = new Mock<IHttpClientFactory>();
        factory
            .Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(httpClient);

        Mock<IEndpointResolver> resolver = new Mock<IEndpointResolver>();
        resolver
            .Setup(r => r.GetEndpointUrlAsync(
                It.IsAny<Guid>(),
                It.IsAny<ChannelEndpointType>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("https://common-api.wildberries.ru");

        ServiceCollection services = new ServiceCollection();
        services.AddSingleton(factory.Object);
        services.AddSingleton(resolver.Object);

        services.AddTransient(sp => new WildberriesApiClient(
            httpClient,
            sp.GetRequiredService<IEndpointResolver>(),
            new FixedConnectionResolver(),
            new AlwaysAllowRateLimiter(),
            Options.Create(new WildberriesImportOptions()),
            NullLogger<WildberriesApiClient>.Instance,
            TimeProvider.System));

        services.AddTransient(sp => new OzonApiClient(
            httpClient,
            sp.GetRequiredService<IHttpClientFactory>(),
            new FixedConnectionResolver(),
            new AlwaysAllowRateLimiter(),
            NullLogger<OzonApiClient>.Instance,
            TimeProvider.System));

        services.AddTransient(sp => new YandexKitApiClient(
            httpClient,
            sp.GetRequiredService<IHttpClientFactory>(),
            NullLogger<YandexKitApiClient>.Instance));

        services.AddKeyedTransient<IChannelApiClient>(
            ChannelCatalog.WildberriesCode, (sp, _) => sp.GetRequiredService<WildberriesApiClient>());
        services.AddKeyedTransient<IChannelApiClient>(
            ChannelCatalog.OzonCode, (sp, _) => sp.GetRequiredService<OzonApiClient>());
        services.AddKeyedTransient<IChannelApiClient>(
            "yandex.kit", (sp, _) => sp.GetRequiredService<YandexKitApiClient>());

        services.AddTransient<IChannelApiClientFactory, ChannelApiClientFactory>();

        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Create_WildberriesTemplate_ReturnsClientBoundToThatTemplate()
    {
        SystemChannelTemplate template = BuildTemplate("wildberries");
        string sellerInfoUrl = "https://common-api.wildberries.ru/api/v1/seller-info";
        string json = """{ "name": "ООО Ромашка", "tin": "7701234567", "trademark": "Ромашка Маркет" }""";

        MockHttpMessageHandler mockHttp = new MockHttpMessageHandler();
        mockHttp.When(HttpMethod.Get, sellerInfoUrl).Respond("application/json", json);

        Mock<IEndpointResolver> resolver = new Mock<IEndpointResolver>();
        resolver
            .Setup(r => r.GetEndpointUrlAsync(
                template.Id,
                ChannelEndpointType.Common,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("https://common-api.wildberries.ru");

        HttpClient httpClient = mockHttp.ToHttpClient();

        Mock<IHttpClientFactory> httpFactory = new Mock<IHttpClientFactory>();
        httpFactory
            .Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(httpClient);

        ServiceCollection services = new ServiceCollection();
        services.AddSingleton(httpFactory.Object);
        services.AddSingleton(resolver.Object);
        services.AddTransient(sp => new WildberriesApiClient(
            httpClient,
            sp.GetRequiredService<IEndpointResolver>(),
            new FixedConnectionResolver(),
            new AlwaysAllowRateLimiter(),
            Options.Create(new WildberriesImportOptions()),
            NullLogger<WildberriesApiClient>.Instance,
            TimeProvider.System));
        services.AddKeyedTransient<IChannelApiClient>(
            ChannelCatalog.WildberriesCode, (sp, _) => sp.GetRequiredService<WildberriesApiClient>());
        services.AddTransient<IChannelApiClientFactory, ChannelApiClientFactory>();

        using ServiceProvider provider = services.BuildServiceProvider();
        IChannelApiClientFactory factory = provider.GetRequiredService<IChannelApiClientFactory>();

        IChannelApiClient client = factory.Create(template);

        client.Should().BeOfType<WildberriesApiClient>();

        // Главное утверждение: клиент из фабрики уже привязан к шаблону
        // и обращение к API не падает с требованием предварительной настройки.
        AccountInfo? accountInfo = await client.GetAccountInfoAsync(
            null, "test-key", null, null, CancellationToken.None);

        accountInfo.Should().NotBeNull();
        accountInfo!.CustomerName.Should().Be("Ромашка Маркет");
        accountInfo.Inn.Should().Be("7701234567");

        resolver.Verify(
            r => r.GetEndpointUrlAsync(
                template.Id,
                ChannelEndpointType.Common,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public void Create_WildberriesTemplate_CodeIsCaseInsensitive()
    {
        SystemChannelTemplate template = BuildTemplate("WildBerries");

        using ServiceProvider provider = BuildProvider(new MockHttpMessageHandler());
        IChannelApiClientFactory factory = provider.GetRequiredService<IChannelApiClientFactory>();

        IChannelApiClient client = factory.Create(template);

        client.Should().BeOfType<WildberriesApiClient>();
    }

    [Fact]
    public void Create_OzonTemplate_ReturnsOzonClient()
    {
        SystemChannelTemplate template = BuildTemplate("ozon");

        using ServiceProvider provider = BuildProvider(new MockHttpMessageHandler());
        IChannelApiClientFactory factory = provider.GetRequiredService<IChannelApiClientFactory>();

        IChannelApiClient client = factory.Create(template);

        client.Should().BeOfType<OzonApiClient>();
    }

    [Fact]
    public void Create_OzonTemplate_ReturnsClientBoundToThatTemplate()
    {
        SystemChannelTemplate template = BuildTemplate("ozon", "https://ozon-seller.example.com");

        using ServiceProvider provider = BuildProvider(new MockHttpMessageHandler());
        IChannelApiClientFactory factory = provider.GetRequiredService<IChannelApiClientFactory>();

        IChannelApiClient client = factory.Create(template);

        OzonApiClient ozonClient = client.Should().BeOfType<OzonApiClient>().Subject;
        ozonClient.BaseUrl.Should().Be("https://ozon-seller.example.com");
    }

    [Fact]
    public void Create_OzonTemplateWithoutApiBaseUrl_FallsBackToPublicEndpoint()
    {
        SystemChannelTemplate template = BuildTemplate("ozon", null);

        using ServiceProvider provider = BuildProvider(new MockHttpMessageHandler());
        IChannelApiClientFactory factory = provider.GetRequiredService<IChannelApiClientFactory>();

        IChannelApiClient client = factory.Create(template);

        OzonApiClient ozonClient = client.Should().BeOfType<OzonApiClient>().Subject;
        ozonClient.BaseUrl.Should().Be("https://api-seller.ozon.ru");
    }

    [Fact]
    public void Create_YandexKitTemplate_ReturnsYandexKitClient()
    {
        SystemChannelTemplate template = BuildTemplate("yandex.kit");

        using ServiceProvider provider = BuildProvider(new MockHttpMessageHandler());
        IChannelApiClientFactory factory = provider.GetRequiredService<IChannelApiClientFactory>();

        IChannelApiClient client = factory.Create(template);

        client.Should().BeOfType<YandexKitApiClient>();
    }

    [Fact]
    public void Create_UnsupportedChannel_ThrowsNotSupportedException()
    {
        SystemChannelTemplate template = BuildTemplate("unknown-marketplace");

        using ServiceProvider provider = BuildProvider(new MockHttpMessageHandler());
        IChannelApiClientFactory factory = provider.GetRequiredService<IChannelApiClientFactory>();

        Action act = () => factory.Create(template);

        act.Should().Throw<NotSupportedException>()
            .WithMessage("*unknown-marketplace*");
    }

    [Fact]
    public void Create_NullTemplate_ThrowsArgumentNullException()
    {
        using ServiceProvider provider = BuildProvider(new MockHttpMessageHandler());
        IChannelApiClientFactory factory = provider.GetRequiredService<IChannelApiClientFactory>();

        Action act = () => factory.Create(null!);

        act.Should().Throw<ArgumentNullException>();
    }
}
