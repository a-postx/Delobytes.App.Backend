using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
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

public class WildberriesOrdersClientTests
{
    private const string StatisticsBaseUrl = "https://statistics-api.wildberries.ru";

    private static readonly Guid TestTemplateId = Guid.Parse("77777777-7777-7777-7777-777777777777");

    private static readonly SystemChannelTemplate TestTemplate = new SystemChannelTemplate
    {
        Id = TestTemplateId,
        Code = "wildberries",
        DisplayName = "Wildberries",
        IsActive = true,
        CreatedAt = DateTimeOffset.UtcNow,
    };

    private static WildberriesOrdersClient BuildClient(
        MockHttpMessageHandler mockHttp,
        RecordingRateLimiter limiter,
        bool bind = true)
    {
        Mock<IEndpointResolver> endpointResolver = new Mock<IEndpointResolver>();
        endpointResolver
            .Setup(r => r.GetEndpointUrlAsync(
                TestTemplateId,
                ChannelEndpointType.Statistics,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(StatisticsBaseUrl);

        WildberriesContext context = new WildberriesContext(endpointResolver.Object);

        if (bind)
        {
            context.Bind(TestTemplate);
        }

        WildberriesRequestPipeline pipeline = new WildberriesRequestPipeline(
            mockHttp.ToHttpClient(),
            limiter,
            NullLogger.Instance,
            TimeProvider.System);

        return new WildberriesOrdersClient(
            pipeline,
            context,
            new FixedConnectionResolver(),
            new WildberriesImportOptions(),
            NullLogger.Instance);
    }

    [Fact]
    public async Task GetOrdersAsync_UnboundClient_Throws()
    {
        WildberriesOrdersClient client = BuildClient(new MockHttpMessageHandler(), new RecordingRateLimiter(), bind: false);

        OrdersRequest request = new OrdersRequest
        {
            DateFrom = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DateTo = new DateTimeOffset(2024, 1, 2, 0, 0, 0, TimeSpan.Zero),
            Selection = OrdersSelectionMode.LastChanged,
            Limit = 100
        };

        Func<Task> act = async () => await client.GetOrdersAsync(Guid.NewGuid(), request, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Template must be bound*");
    }

    [Fact]
    public async Task GetOrdersAsync_SchemaSet_Throws()
    {
        WildberriesOrdersClient client = BuildClient(new MockHttpMessageHandler(), new RecordingRateLimiter());

        OrdersRequest request = new OrdersRequest
        {
            DateFrom = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DateTo = new DateTimeOffset(2024, 1, 2, 0, 0, 0, TimeSpan.Zero),
            Selection = OrdersSelectionMode.LastChanged,
            Schema = OrdersSchema.Fbs,
            Limit = 100
        };

        Func<Task> act = async () => await client.GetOrdersAsync(Guid.NewGuid(), request, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*does not support OrdersRequest.Schema*");
    }

    [Fact]
    public async Task GetOrdersAsync_PlacedAcrossTwoMskDays_ThrowsBeforeIssuingRequest()
    {
        int issuedRequests = 0;

        MockHttpMessageHandler mockHttp = new MockHttpMessageHandler();
        mockHttp
            .When("*")
            .Respond(request =>
            {
                Interlocked.Increment(ref issuedRequests);

                return Task.FromResult(new HttpResponseMessage());
            });

        WildberriesOrdersClient client = BuildClient(mockHttp, new RecordingRateLimiter());

        OrdersRequest request = new OrdersRequest
        {
            DateFrom = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DateTo = new DateTimeOffset(2024, 1, 1, 22, 0, 0, TimeSpan.Zero),
            Selection = OrdersSelectionMode.Placed,
            Limit = 100
        };

        Func<Task> act = async () => await client.GetOrdersAsync(Guid.NewGuid(), request, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*flag=1 selects orders of a single calendar day*");
        issuedRequests.Should().Be(0);
    }

    [Fact]
    public async Task GetOrdersAsync_ValidEmptyResponse_ReportsSuccessToLimiter()
    {
        RecordingRateLimiter limiter = new RecordingRateLimiter();

        MockHttpMessageHandler mockHttp = new MockHttpMessageHandler();
        mockHttp
            .When(HttpMethod.Get, $"{StatisticsBaseUrl}/api/v1/supplier/orders*")
            .Respond("application/json", "[]");

        WildberriesOrdersClient client = BuildClient(mockHttp, limiter);

        OrdersRequest request = new OrdersRequest
        {
            DateFrom = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
            DateTo = new DateTimeOffset(2024, 1, 2, 0, 0, 0, TimeSpan.Zero),
            Selection = OrdersSelectionMode.LastChanged,
            Limit = 100
        };

        OrdersPage page = await client.GetOrdersAsync(Guid.NewGuid(), request, CancellationToken.None);

        page.Orders.Should().BeEmpty();
        page.Throttled.Should().BeFalse();
        limiter.SuccessReports.Should().Be(1);
    }
}
