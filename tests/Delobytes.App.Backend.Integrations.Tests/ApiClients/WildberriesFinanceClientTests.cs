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

public class WildberriesFinanceClientTests
{
    private const string FinanceBaseUrl = "https://finance-api.wildberries.ru";
    private const string ReportUrl = FinanceBaseUrl + "/api/finance/v1/sales-reports/detailed";

    private static readonly Guid TestTemplateId = Guid.Parse("88888888-8888-8888-8888-888888888888");

    private static readonly SystemChannelTemplate TestTemplate = new SystemChannelTemplate
    {
        Id = TestTemplateId,
        Code = "wildberries",
        DisplayName = "Wildberries",
        IsActive = true,
        CreatedAt = DateTimeOffset.UtcNow,
    };

    private static WildberriesFinanceClient BuildClient(
        MockHttpMessageHandler mockHttp,
        WildberriesImportOptions? options = null,
        bool bind = true)
    {
        Mock<IEndpointResolver> endpointResolver = new Mock<IEndpointResolver>();
        endpointResolver
            .Setup(r => r.GetEndpointUrlAsync(
                TestTemplateId,
                ChannelEndpointType.Finance,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(FinanceBaseUrl);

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

        return new WildberriesFinanceClient(
            pipeline,
            context,
            new FixedConnectionResolver(),
            options ?? new WildberriesImportOptions(),
            NullLogger.Instance);
    }

    [Fact]
    public async Task GetFinanceEntriesAsync_UnboundClient_Throws()
    {
        WildberriesFinanceClient client = BuildClient(new MockHttpMessageHandler(), bind: false);

        FinanceEntriesRequest request = new FinanceEntriesRequest
        {
            From = new DateOnly(2026, 7, 27),
            To = new DateOnly(2026, 8, 2),
        };

        Func<Task> act = async () => await client.GetFinanceEntriesAsync(Guid.NewGuid(), request, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Template must be bound*");
    }

    [Fact]
    public async Task GetFinanceEntriesAsync_InvalidCursor_SendsZeroRrdId()
    {
        string? capturedBody = null;

        MockHttpMessageHandler mockHttp = new MockHttpMessageHandler();
        mockHttp
            .When(HttpMethod.Post, ReportUrl)
            .With(request =>
            {
                capturedBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return true;
            })
            .Respond("application/json", "[]");

        WildberriesFinanceClient client = BuildClient(mockHttp);

        FinanceEntriesPage page = await client.GetFinanceEntriesAsync(
            Guid.NewGuid(),
            new FinanceEntriesRequest
            {
                From = new DateOnly(2026, 7, 27),
                To = new DateOnly(2026, 8, 2),
                Cursor = "not-a-number",
            },
            CancellationToken.None);

        capturedBody.Should().Contain("\"rrdId\":0");
        page.IsComplete.Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task GetFinanceEntriesAsync_NonPositivePageLimit_FallsBackToDefault(int configuredLimit)
    {
        string? capturedBody = null;

        MockHttpMessageHandler mockHttp = new MockHttpMessageHandler();
        mockHttp
            .When(HttpMethod.Post, ReportUrl)
            .With(request =>
            {
                capturedBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return true;
            })
            .Respond("application/json", "[]");

        WildberriesFinanceClient client = BuildClient(
            mockHttp,
            new WildberriesImportOptions { FinanceReportPageLimit = configuredLimit });

        await client.GetFinanceEntriesAsync(
            Guid.NewGuid(),
            new FinanceEntriesRequest
            {
                From = new DateOnly(2026, 7, 27),
                To = new DateOnly(2026, 8, 2),
            },
            CancellationToken.None);

        capturedBody.Should().Contain("\"limit\":20000");
    }
}
