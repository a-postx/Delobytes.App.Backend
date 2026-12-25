using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RichardSzalay.MockHttp;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.ApiClients;

public class WildberriesAccountInfoClientTests
{
    private const string CommonBaseUrl = "https://common-api.wildberries.ru";
    private const string SellerInfoUrl = CommonBaseUrl + "/api/v1/seller-info";

    private static readonly Guid TestTemplateId = Guid.Parse("99999999-9999-9999-9999-999999999999");

    private static readonly SystemChannelTemplate TestTemplate = new SystemChannelTemplate
    {
        Id = TestTemplateId,
        Code = "wildberries",
        DisplayName = "Wildberries",
        IsActive = true,
        CreatedAt = DateTimeOffset.UtcNow,
    };

    private static WildberriesAccountInfoClient BuildClient(
        MockHttpMessageHandler mockHttp,
        bool bind = true)
    {
        Mock<IEndpointResolver> endpointResolver = new Mock<IEndpointResolver>();
        endpointResolver
            .Setup(r => r.GetEndpointUrlAsync(
                TestTemplateId,
                ChannelEndpointType.Common,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(CommonBaseUrl);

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

        return new WildberriesAccountInfoClient(pipeline, context, NullLogger.Instance);
    }

    [Fact]
    public async Task GetAccountInfoAsync_UnboundClient_Throws()
    {
        WildberriesAccountInfoClient client = BuildClient(new MockHttpMessageHandler(), bind: false);

        Func<Task> act = async () =>
            await client.GetAccountInfoAsync(null, "test-key", null, null, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Template must be bound*");
    }

    [Fact]
    public async Task GetAccountInfoAsync_SendsExplicitBearerAndConnectionId()
    {
        Guid connectionId = Guid.NewGuid();
        string? capturedAuthorization = null;
        Guid? capturedConnectionId = null;

        MockHttpMessageHandler mockHttp = new MockHttpMessageHandler();
        mockHttp
            .When(HttpMethod.Get, SellerInfoUrl)
            .Respond(request =>
            {
                capturedAuthorization = request.Headers.Authorization?.ToString();
                capturedConnectionId = request.Options.TryGetValue(
                    WildberriesAuthHandler.ConnectionIdOptionKey, out Guid value)
                    ? value
                    : (Guid?)null;

                HttpResponseMessage response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{ "name": "ООО Ромашка", "tin": "7701234567", "trademark": "Ромашка" }""",
                        Encoding.UTF8,
                        "application/json"),
                };

                return Task.FromResult(response);
            });

        WildberriesAccountInfoClient client = BuildClient(mockHttp);

        AccountInfo? result = await client.GetAccountInfoAsync(
            connectionId, "my-wb-key", null, null, CancellationToken.None);

        capturedAuthorization.Should().Be("Bearer my-wb-key");
        capturedConnectionId.Should().Be(connectionId);
        result.Should().NotBeNull();
        result!.LegalName.Should().Be("ООО Ромашка");
        result.Inn.Should().Be("7701234567");
    }
}
