using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Contracts.Catalog;
using Delobytes.App.Backend.Integrations.Application.DTOs;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Application.Options;
using Delobytes.App.Backend.Integrations.Contracts.Models;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using RichardSzalay.MockHttp;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.ApiClients;

/// <summary>
/// Covers the Wildberries state pass: the trash listing is a separate endpoint with its own cursor
/// (trashedAt/nmID) and reports cards absent from the main listing.
/// </summary>
public class WildberriesApiClientGetProductStatesTests
{
    private const string ContentBaseUrl = "https://content-api.wildberries.ru";
    private const string TrashUrl = "https://content-api.wildberries.ru/content/v2/get/cards/trash";

    private static readonly Guid TestTemplateId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly SystemChannelTemplate TestTemplate = new SystemChannelTemplate
    {
        Id = TestTemplateId,
        Code = "wildberries",
        DisplayName = "Wildberries",
        IsActive = true,
        CreatedAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task GetProductStatesAsync_TrashedScope_SendsTrashRequestAndMapsTrashed()
    {
        string? requestBody = null;

        string json = """
        {
            "cards": [
                { "nmID": 111, "vendorCode": "A" },
                { "nmID": 222, "vendorCode": "B" }
            ],
            "cursor": {
                "trashedAt": "2024-01-15T12:30:00Z",
                "nmID": 222,
                "total": 2
            }
        }
        """;

        MockHttpMessageHandler mockHttp = new MockHttpMessageHandler();
        mockHttp
            .When(HttpMethod.Post, TrashUrl)
            .With(request =>
            {
                requestBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return true;
            })
            .Respond("application/json", json);

        WildberriesApiClient client = BuildClient(mockHttp);

        ApiResponse<ProductStatesData> result = await client.GetProductStatesAsync(
            Guid.NewGuid(), ProductStateScope.Trashed, cursor: null, limit: 50, CancellationToken.None);

        using JsonDocument body = JsonDocument.Parse(requestBody!);
        JsonElement settings = body.RootElement.GetProperty("settings");
        settings.GetProperty("cursor").GetProperty("limit").GetInt32().Should().Be(50);
        settings.GetProperty("cursor").TryGetProperty("trashedAt", out _).Should().BeFalse();
        settings.GetProperty("cursor").TryGetProperty("nmID", out _).Should().BeFalse();
        settings.GetProperty("sort").GetProperty("ascending").GetBoolean().Should().BeTrue();

        result.IsSuccess.Should().BeTrue();
        result.Data!.States.Should().HaveCount(2);
        result.Data.States[0].ExternalProductId.Should().Be("111");
        result.Data.States[0].Status.Should().Be(ChannelProductStatus.Trashed);
        result.Data.States[0].ExternalStatus.Should().Be("trash");
        result.Data.States[1].ExternalProductId.Should().Be("222");
        result.Data.NextCursor.Should().BeNull("a short page ends the trash listing");
    }

    [Fact]
    public async Task GetProductStatesAsync_FullPage_ReturnsCursorAndSendsItOnNextRequest()
    {
        string? requestBody = null;

        string json = """
        {
            "cards": [
                { "nmID": 111 },
                { "nmID": 222 }
            ],
            "cursor": {
                "trashedAt": "2024-01-15T12:30:00Z",
                "nmID": 222,
                "total": 100
            }
        }
        """;

        MockHttpMessageHandler mockHttp = new MockHttpMessageHandler();
        mockHttp
            .When(HttpMethod.Post, TrashUrl)
            .With(request =>
            {
                requestBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return true;
            })
            .Respond("application/json", json);

        WildberriesApiClient client = BuildClient(mockHttp);

        ApiResponse<ProductStatesData> firstPage = await client.GetProductStatesAsync(
            Guid.NewGuid(), ProductStateScope.Trashed, cursor: null, limit: 2, CancellationToken.None);

        firstPage.Data!.NextCursor.Should().NotBeNull();
        firstPage.Data.NextCursor!.UpdatedAt.Should().Be("2024-01-15T12:30:00Z");
        firstPage.Data.NextCursor.ProductId.Should().Be(222);

        ApiResponse<ProductStatesData> secondPage = await client.GetProductStatesAsync(
            Guid.NewGuid(),
            ProductStateScope.Trashed,
            firstPage.Data.NextCursor,
            limit: 2,
            CancellationToken.None);

        using JsonDocument body = JsonDocument.Parse(requestBody!);
        JsonElement cursor = body.RootElement.GetProperty("settings").GetProperty("cursor");
        cursor.GetProperty("trashedAt").GetString().Should().Be("2024-01-15T12:30:00Z");
        cursor.GetProperty("nmID").GetInt64().Should().Be(222);

        secondPage.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task GetProductStatesAsync_UnsupportedScope_Throws()
    {
        MockHttpMessageHandler mockHttp = new MockHttpMessageHandler();
        WildberriesApiClient client = BuildClient(mockHttp);

        Func<Task> act = async () => await client.GetProductStatesAsync(
            Guid.NewGuid(), ProductStateScope.All, cursor: null, limit: 50, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task GetProductStatesAsync_Unauthorized_ReturnsFailure()
    {
        MockHttpMessageHandler mockHttp = new MockHttpMessageHandler();
        mockHttp
            .When(HttpMethod.Post, TrashUrl)
            .Respond(System.Net.HttpStatusCode.Unauthorized, "application/json", """{"error":"auth"}""");

        WildberriesApiClient client = BuildClient(mockHttp);

        ApiResponse<ProductStatesData> result = await client.GetProductStatesAsync(
            Guid.NewGuid(), ProductStateScope.Trashed, cursor: null, limit: 50, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(401);
        result.ErrorMessage.Should().Contain("Authentication failed");
    }

    private static WildberriesApiClient BuildClient(MockHttpMessageHandler mockHttp)
    {
        Mock<IEndpointResolver> endpointResolver = new Mock<IEndpointResolver>();
        endpointResolver
            .Setup(r => r.GetEndpointUrlAsync(
                TestTemplateId,
                ChannelEndpointType.Content,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(ContentBaseUrl);

        WildberriesApiClient client = new WildberriesApiClient(
            mockHttp.ToHttpClient(),
            endpointResolver.Object,
            new FixedConnectionResolver(),
            new AlwaysAllowRateLimiter(),
            Options.Create(new WildberriesImportOptions()),
            NullLogger<WildberriesApiClient>.Instance,
            TimeProvider.System);

        client.SetTemplate(TestTemplate);

        return client;
    }
}
