using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;

namespace Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries;

/// <summary>
/// Template binding and endpoint resolution shared by the facade and every capability client, so
/// "not bound yet" is one guard instead of one per method group.
/// </summary>
internal sealed class WildberriesContext
{
    private readonly IEndpointResolver _endpointResolver;

    public WildberriesContext(IEndpointResolver endpointResolver)
    {
        _endpointResolver = endpointResolver;
    }

    /// <summary>
    /// Gets the identifier of the bound template, or null when the client was not obtained through
    /// the factory.
    /// </summary>
    public Guid? TemplateId { get; private set; }

    /// <summary>
    /// Gets the code of the bound channel template, or null until the template is bound.
    /// </summary>
    public string? ChannelCode { get; private set; }

    public void Bind(SystemChannelTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);

        TemplateId = template.Id;
        ChannelCode = template.Code;
    }

    public string RequireChannelCode()
    {
        return ChannelCode ?? throw new InvalidOperationException(
            "Template must be bound before reading ChannelCode. Obtain the client from IChannelApiClientFactory.");
    }

    public Guid RequireTemplateId()
    {
        return TemplateId ?? throw new InvalidOperationException(
            "Template must be bound before calling API methods. Obtain the client from IChannelApiClientFactory.");
    }

    /// <summary>
    /// Resolves the base URL of the bound template for one endpoint group.
    /// </summary>
    public Task<string> GetEndpointUrlAsync(ChannelEndpointType endpointType, CancellationToken cancellationToken)
    {
        return _endpointResolver.GetEndpointUrlAsync(RequireTemplateId(), endpointType, cancellationToken);
    }
}
