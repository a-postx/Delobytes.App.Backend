using Delobytes.App.Backend.Integrations.Application.DTOs.Connections;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using MediatR;

namespace Delobytes.App.Backend.Integrations.Application.Queries;

public class GetConnectionsQuery : IRequest<GetConnectionsResponse>
{
}

public class GetConnectionsQueryHandler : IRequestHandler<GetConnectionsQuery, GetConnectionsResponse>
{
    private readonly IConnectionRepository _connectionRepository;

    public GetConnectionsQueryHandler(IConnectionRepository connectionRepository)
    {
        _connectionRepository = connectionRepository;
    }

    public async Task<GetConnectionsResponse> Handle(
        GetConnectionsQuery request,
        CancellationToken cancellationToken)
    {
        List<Connection> connections =
            await _connectionRepository.GetAllByTenantAsync(cancellationToken);

        // The endpoint feeds import pickers, which can only run against a live connection. Paused and
        // half-provisioned rows belong to the catalogue endpoint, not here.
        List<ConnectionDto> items = connections
            .Where(c => c.Status == ConnectionStatus.Active)
            .Select(c => new ConnectionDto
            {
                Id = c.Id,
                ChannelId = c.ChannelId,
                TemplateCode = c.SystemChannelTemplate?.Code ?? string.Empty,
                TemplateDisplayName = c.SystemChannelTemplate?.DisplayName ?? string.Empty,
                IsActive = c.IsActive,
                CreatedAt = c.CreatedAt,
                MaskedApiKey = c.ApiKey.Length >= 6
                    ? new string('*', c.ApiKey.Length - 6) + c.ApiKey[^6..]
                    : null,
                CustomerName = c.CustomerName,
                CustomerLegalName = c.CustomerLegalName,
                CustomerInn = c.CustomerInn,
            })
            .ToList();

        return new GetConnectionsResponse { Items = items };
    }
}
