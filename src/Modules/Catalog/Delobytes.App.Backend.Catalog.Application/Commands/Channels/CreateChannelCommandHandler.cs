using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Contracts.Errors;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Commands.Channels;

/// <summary>
/// Creates a sales channel (Channel) as an independent business entity.
/// A Connection (Integrations module) can be attached to it afterwards, but the channel
/// itself, its costs and its historical data exist regardless of connection status.
/// </summary>
public class CreateChannelCommand : IRequest<CreateChannelResponse>, IRequireRole
{
    public string Name { get; set; } = default!;

    /// <summary>
    /// Optional reference to a system channel template id (Wildberries, Ozon, etc.) from the
    /// Integrations module. Loose reference by design — no cross-module FK. Null means a custom channel.
    /// </summary>
    public Guid? SystemChannelTemplateId { get; set; }

    /// <summary>
    /// System channel template code (e.g. "wildberries", "ozon", "yandex.kit"), or null for a
    /// custom channel. Passed by the caller instead of looked up, because Catalog has no FK
    /// reference to SystemChannelTemplate in Integrations.
    /// </summary>
    public string? Code { get; set; }

    /// <summary>Custom API URL, only meaningful when SystemChannelTemplateId is null.</summary>
    public string? CustomApiUrl { get; set; }

    public Role[] AllowedRoles => new[] { Role.Manager, Role.Administrator };
}

public class CreateChannelResponse
{
    public Guid Id { get; set; }
}

public class CreateChannelCommandHandler : IRequestHandler<CreateChannelCommand, CreateChannelResponse>
{
    private readonly IChannelRepository _repository;

    public CreateChannelCommandHandler(IChannelRepository repository)
    {
        _repository = repository;
    }

    public async Task<CreateChannelResponse> Handle(CreateChannelCommand request, CancellationToken cancellationToken)
    {
        List<Channel> existing = await _repository.GetAllAsync(cancellationToken);

        EnsureNotDuplicate(request, existing);

        Channel channel = new Channel
        {
            Id = EntityId.New(),
            SystemChannelTemplateId = request.SystemChannelTemplateId,
            Name = request.Name,
            Code = request.Code,
            CustomApiUrl = request.CustomApiUrl,
            IsCustom = request.SystemChannelTemplateId == null,
            IsActive = true
        };

        _repository.Add(channel);
        await _repository.SaveChangesAsync(cancellationToken);

        return new CreateChannelResponse { Id = channel.Id };
    }

    /// <summary>
    /// Rejects a channel that would duplicate an existing one. A manual channel and the channel
    /// provisioned from a connection are two rows for the same marketplace: the connection and its
    /// imports point at one of them while costs and reports spread over both. The unique index on
    /// (TenantId, SystemChannelTemplateId) stays the backstop for the template case; code and name
    /// have no such index, so the check happens here.
    /// </summary>
    private static void EnsureNotDuplicate(CreateChannelCommand request, IReadOnlyCollection<Channel> existing)
    {
        if (request.SystemChannelTemplateId.HasValue
            && existing.Any(channel => channel.SystemChannelTemplateId == request.SystemChannelTemplateId))
        {
            throw new AppException(
                CatalogErrorCodes.ChannelDuplicate,
                "Канал для этого шаблона уже существует.");
        }

        string? code = Normalize(request.Code);

        if (code != null
            && existing.Any(channel => string.Equals(
                Normalize(channel.Code),
                code,
                StringComparison.OrdinalIgnoreCase)))
        {
            throw new AppException(
                CatalogErrorCodes.ChannelDuplicate,
                $"Канал с кодом '{code}' уже существует.");
        }

        string name = Normalize(request.Name) ?? string.Empty;

        if (name.Length > 0
            && existing.Any(channel => string.Equals(
                Normalize(channel.Name),
                name,
                StringComparison.OrdinalIgnoreCase)))
        {
            throw new AppException(
                CatalogErrorCodes.ChannelDuplicate,
                $"Канал с названием '{name}' уже существует.");
        }
    }

    private static string? Normalize(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
