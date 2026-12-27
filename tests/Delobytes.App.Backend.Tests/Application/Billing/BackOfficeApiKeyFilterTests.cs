using Delobytes.App.Backend.Billing.Api.Filters;
using Delobytes.App.Backend.Billing.Application.Options;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Tests.Application.Billing;

/// <summary>
/// Tests for the shared-secret guard of back-office billing endpoints.
/// </summary>
public sealed class BackOfficeApiKeyFilterTests
{
    private static AuthorizationFilterContext BuildContext(string? headerValue)
    {
        DefaultHttpContext httpContext = new DefaultHttpContext();

        if (headerValue is not null)
        {
            httpContext.Request.Headers["X-BackOffice-Key"] = headerValue;
        }

        ActionContext actionContext = new ActionContext(
            httpContext,
            new RouteData(),
            new ActionDescriptor());

        return new AuthorizationFilterContext(actionContext, new List<IFilterMetadata>());
    }

    [Fact]
    public void OnAuthorization_EmptyConfiguredKey_DeniesAccess()
    {
        BackOfficeApiKeyFilter filter = new BackOfficeApiKeyFilter(
            Microsoft.Extensions.Options.Options.Create(new BillingOptions { BackOfficeApiKey = null }));
        AuthorizationFilterContext context = BuildContext("any");

        filter.OnAuthorization(context);

        ObjectResult result = context.Result.Should().BeOfType<ObjectResult>().Subject;
        result.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong")]
    [InlineData("secret-key-2")]
    public void OnAuthorization_MissingOrWrongKey_DeniesAccess(string? headerValue)
    {
        BackOfficeApiKeyFilter filter = new BackOfficeApiKeyFilter(
            Microsoft.Extensions.Options.Options.Create(new BillingOptions { BackOfficeApiKey = "secret-key-1" }));
        AuthorizationFilterContext context = BuildContext(headerValue);

        filter.OnAuthorization(context);

        ObjectResult result = context.Result.Should().BeOfType<ObjectResult>().Subject;
        result.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }

    [Fact]
    public void OnAuthorization_CorrectKey_AllowsExecution()
    {
        BackOfficeApiKeyFilter filter = new BackOfficeApiKeyFilter(
            Microsoft.Extensions.Options.Options.Create(new BillingOptions { BackOfficeApiKey = "secret-key-1" }));
        AuthorizationFilterContext context = BuildContext("secret-key-1");

        filter.OnAuthorization(context);

        context.Result.Should().BeNull();
    }
}
