using Delobytes.App.Backend.Integrations.Application.DTOs.Catalog;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using MediatR;

namespace Delobytes.App.Backend.Integrations.Application.Queries;

/// <summary>
/// Returns the sales channel catalogue: every active template plus the tenant's connection state.
/// </summary>
public class GetCatalogQuery : IRequest<GetCatalogResponse>
{
}

public class GetCatalogQueryHandler : IRequestHandler<GetCatalogQuery, GetCatalogResponse>
{
    private readonly ISystemChannelTemplateRepository _templateRepository;
    private readonly IConnectionRepository _connectionRepository;

    public GetCatalogQueryHandler(
        ISystemChannelTemplateRepository templateRepository,
        IConnectionRepository connectionRepository)
    {
        _templateRepository = templateRepository;
        _connectionRepository = connectionRepository;
    }

    public async Task<GetCatalogResponse> Handle(GetCatalogQuery request, CancellationToken cancellationToken)
    {
        List<SystemChannelTemplate> templates = ChannelTemplateOrder.Sort(
            await _templateRepository.GetAllActiveAsync(cancellationToken));

        List<Connection> connections = await _connectionRepository
            .GetAllByTenantAsync(cancellationToken);

        // A card equals a marketplace, so the template is the key. The unique index makes the group
        // single-valued; ordering is only a safety net for tenants created before that index existed.
        Dictionary<Guid, Connection> connectionByTemplate = connections
            .GroupBy(c => c.SystemChannelTemplateId)
            .ToDictionary(
                group => group.Key,
                group => group.OrderByDescending(c => c.CreatedAt).First());

        List<CatalogCardDto> items = new List<CatalogCardDto>(templates.Count);

        foreach (SystemChannelTemplate template in templates)
        {
            connectionByTemplate.TryGetValue(template.Id, out Connection? connection);

            items.Add(new CatalogCardDto
            {
                TemplateCode = template.Code,
                DisplayName = template.DisplayName,
                Description = template.Description,
                ApiVersion = template.ApiVersion,
                ChannelId = connection?.ChannelId,
                ConnectionId = connection?.Id,
                State = MapState(connection?.Status),
                MaskedApiKey = ApiKeyMask.Mask(connection?.ApiKey),
                CustomerName = connection?.CustomerName,
                CustomerLegalName = connection?.CustomerLegalName,
                CustomerInn = connection?.CustomerInn,
                ClientId = ConnectionSettings.GetSellerId(connection?.Settings),
                LastSyncAt = connection?.LastSyncAt,

            });
        }

        return new GetCatalogResponse { Items = items };
    }

    private static CatalogCardState MapState(ConnectionStatus? status)
    {
        return status switch
        {
            ConnectionStatus.Provisioning => CatalogCardState.Provisioning,
            ConnectionStatus.Active => CatalogCardState.Connected,
            ConnectionStatus.Inactive => CatalogCardState.Inactive,
            ConnectionStatus.Failed => CatalogCardState.Failed,
            ConnectionStatus.CredentialsRejected => CatalogCardState.CredentialsRejected,
            _ => CatalogCardState.Available,
        };
    }
}
