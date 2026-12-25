using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Integrations.Application.DTOs;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Application.Options;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RichardSzalay.MockHttp;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.ApiClients;

public class WildberriesProductsClientTests
{
    private const string ContentBaseUrl = "https://content-api.wildberries.ru";
    private const string TrashUrl = "https://content-api.wildberries.ru/content/v2/get/cards/trash";

    private static readonly Guid TestTemplateId = Guid.Parse("66666666-6666-6666-6666-666666666666");

    private static readonly SystemChannelTemplate TestTemplate = new SystemChannelTemplate
    {
        Id = TestTemplateId,
        Code = "wildberries",
        DisplayName = "Wildberries",
        IsActive = true,
        CreatedAt = DateTimeOffset.UtcNow,
    };

    private static WildberriesProductsClient BuildClient(
        MockHttpMessageHandler mockHttp,
        WildberriesImportOptions? options = null,
        bool bind = true)
    {
        Mock<IEndpointResolver> endpointResolver = new Mock<IEndpointResolver>();
        endpointResolver
            .Setup(r => r.GetEndpointUrlAsync(
                TestTemplateId,
                ChannelEndpointType.Content,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(ContentBaseUrl);

        WildberriesContext context = new WildberriesContext(endpointResolver.Object);

        if (bind)
        {
            context.Bind(TestTemplate);
        }

        WildberriesRequestPipeline pipeline = new WildberriesRequestPipeline(
            mockHttp.ToHttpClient(),
            new AlwaysAllowRateLimiter(),
            NullLogger.Instance,
            TimeProvider.System);

        WildberriesProductsClient client = new WildberriesProductsClient(
            pipeline,
            context,
            new FixedConnectionResolver(),
            options ?? new WildberriesImportOptions(),
            NullLogger.Instance,
            TimeProvider.System);

        client.DeserializationRetryDelay = TimeSpan.FromMilliseconds(1);

        return client;
    }

    [Fact]
    public void StateScopes_ContainsOnlyTrashed()
    {
        WildberriesProductsClient client = BuildClient(new MockHttpMessageHandler());

        client.StateScopes.Should().Equal(ProductStateScope.Trashed);
    }

    [Fact]
    public async Task GetProductCardsAsync_UnboundClient_Throws()
    {
        WildberriesProductsClient client = BuildClient(new MockHttpMessageHandler(), bind: false);

        Func<Task> act = async () =>
            await client.GetProductCardsAsync(Guid.NewGuid(), cursor: null, limit: 50, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Template must be bound*");
    }

    [Fact]
    public async Task GetProductStatesAsync_UnboundClient_Throws()
    {
        WildberriesProductsClient client = BuildClient(new MockHttpMessageHandler(), bind: false);

        Func<Task> act = async () => await client.GetProductStatesAsync(
            Guid.NewGuid(), ProductStateScope.Trashed, cursor: null, limit: 50, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Template must be bound*");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task GetProductCardsAsync_LimitOutOfRange_ThrowsArgumentOutOfRange(int limit)
    {
        WildberriesProductsClient client = BuildClient(new MockHttpMessageHandler());

        Func<Task> act = async () =>
            await client.GetProductCardsAsync(Guid.NewGuid(), cursor: null, limit: limit, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task GetProductStatesAsync_LimitOutOfRange_ThrowsArgumentOutOfRange(int limit)
    {
        WildberriesProductsClient client = BuildClient(new MockHttpMessageHandler());

        Func<Task> act = async () => await client.GetProductStatesAsync(
            Guid.NewGuid(), ProductStateScope.Trashed, cursor: null, limit: limit, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task GetProductStatesAsync_MalformedBodyThenValid_RetriesAndReturnsStates()
    {
        int attempts = 0;

        string validJson = """
        {
            "cards": [ { "nmID": 111 }, { "nmID": 222 } ],
            "cursor": { "trashedAt": "2024-01-15T12:30:00Z", "nmID": 222, "total": 2 }
        }
        """;

        MockHttpMessageHandler mockHttp = new MockHttpMessageHandler();
        mockHttp
            .When(HttpMethod.Post, TrashUrl)
            .Respond(request =>
            {
                int attempt = Interlocked.Increment(ref attempts);

                HttpResponseMessage response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        attempt == 1 ? "{not-json" : validJson,
                        Encoding.UTF8,
                        "application/json"),
                };

                return Task.FromResult(response);
            });

        WildberriesProductsClient client = BuildClient(mockHttp);

        ApiResponse<ProductStatesData> result = await client.GetProductStatesAsync(
            Guid.NewGuid(), ProductStateScope.Trashed, cursor: null, limit: 50, CancellationToken.None);

        attempts.Should().Be(2);
        result.IsSuccess.Should().BeTrue();
        result.Data!.States.Should().HaveCount(2);
    }
}
