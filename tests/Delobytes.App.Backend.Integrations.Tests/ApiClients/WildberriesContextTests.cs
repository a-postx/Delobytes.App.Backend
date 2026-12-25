using System;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.ApiClients;

public class WildberriesContextTests
{
    private static readonly Guid TestTemplateId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    private static SystemChannelTemplate BuildTemplate()
    {
        return new SystemChannelTemplate
        {
            Id = TestTemplateId,
            Code = "wildberries",
            DisplayName = "Wildberries",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    [Fact]
    public void RequireTemplateId_BeforeBind_Throws()
    {
        WildberriesContext context = new WildberriesContext(Mock.Of<IEndpointResolver>());

        Action act = () => context.RequireTemplateId();

        act.Should().Throw<InvalidOperationException>().WithMessage("*Template must be bound*");
    }

    [Fact]
    public void RequireChannelCode_BeforeBind_Throws()
    {
        WildberriesContext context = new WildberriesContext(Mock.Of<IEndpointResolver>());

        Action act = () => context.RequireChannelCode();

        act.Should().Throw<InvalidOperationException>().WithMessage("*Template must be bound*");
    }

    [Fact]
    public void Bind_SetsTemplateIdAndChannelCode()
    {
        WildberriesContext context = new WildberriesContext(Mock.Of<IEndpointResolver>());

        context.Bind(BuildTemplate());

        context.TemplateId.Should().Be(TestTemplateId);
        context.RequireTemplateId().Should().Be(TestTemplateId);
        context.RequireChannelCode().Should().Be("wildberries");
    }

    [Fact]
    public async Task GetEndpointUrlAsync_ResolvesBoundTemplateForRequestedEndpointType()
    {
        const string ContentUrl = "https://content-api.wildberries.ru";

        Mock<IEndpointResolver> endpointResolver = new Mock<IEndpointResolver>();
        endpointResolver
            .Setup(r => r.GetEndpointUrlAsync(
                TestTemplateId,
                ChannelEndpointType.Content,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(ContentUrl);

        WildberriesContext context = new WildberriesContext(endpointResolver.Object);
        context.Bind(BuildTemplate());

        string baseUrl = await context.GetEndpointUrlAsync(ChannelEndpointType.Content, CancellationToken.None);

        baseUrl.Should().Be(ContentUrl);
        endpointResolver.Verify(
            r => r.GetEndpointUrlAsync(
                TestTemplateId,
                ChannelEndpointType.Content,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
