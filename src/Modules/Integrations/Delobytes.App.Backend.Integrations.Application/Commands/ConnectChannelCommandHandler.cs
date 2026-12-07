using System.Text.Json;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Integrations.Application.DTOs.Catalog;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Contracts.Errors;
using Delobytes.App.Backend.Integrations.Contracts.Events;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using FluentValidation;
using MediatR;

namespace Delobytes.App.Backend.Integrations.Application.Commands;

/// <summary>
/// Connects the tenant to a marketplace by template code: validates the credentials and asks Catalog
/// to create the channel, whose identifier is minted here so no synchronous call is needed.
/// </summary>
public class ConnectChannelCommand : IRequest<ConnectChannelResponse>, IRequireRole
{
    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Manager, Role.Administrator };

    public string TemplateCode { get; set; } = default!;

    public string ApiKey { get; set; } = default!;

    public string? ApiSecret { get; set; }

    public Dictionary<string, string>? Settings { get; set; }
}

public class ConnectChannelCommandValidator : AbstractValidator<ConnectChannelCommand>
{
    public ConnectChannelCommandValidator()
    {
        // No ChannelId: the channel is created by Catalog from ConnectionProvisioningStartedEvent,
        // so the caller no longer has to create one first.
        RuleFor(x => x.TemplateCode).NotEmpty();
        RuleFor(x => x.ApiKey).NotEmpty().MinimumLength(10);
    }
}

public class ConnectChannelCommandHandler : IRequestHandler<ConnectChannelCommand, ConnectChannelResponse>
{
    private readonly ISystemChannelTemplateRepository _templateRepository;
    private readonly IConnectionRepository _connectionRepository;
    private readonly IApiKeyValidatorFactory _validatorFactory;
    private readonly IChannelApiClientFactory _channelApiClientFactory;
    private readonly IEventPublisher _eventPublisher;

    public ConnectChannelCommandHandler(
        ISystemChannelTemplateRepository templateRepository,
        IConnectionRepository connectionRepository,
        IApiKeyValidatorFactory validatorFactory,
        IChannelApiClientFactory channelApiClientFactory,
        IEventPublisher eventPublisher)
    {
        _templateRepository = templateRepository;
        _connectionRepository = connectionRepository;
        _validatorFactory = validatorFactory;
        _channelApiClientFactory = channelApiClientFactory;
        _eventPublisher = eventPublisher;
    }

    public async Task<ConnectChannelResponse> Handle(
        ConnectChannelCommand request,
        CancellationToken cancellationToken)
    {
        SystemChannelTemplate? template = await _templateRepository
            .GetByCodeAsync(request.TemplateCode, cancellationToken) ?? throw new AppException(IntegrationsErrorCodes.ChannelTemplateNotFound);

        Connection? existing = await _connectionRepository
            .FindByTemplateAsync(template.Id, cancellationToken);

        if (existing is { Status: ConnectionStatus.Active or ConnectionStatus.Provisioning })
        {
            // A double click and a lost response land here too: the UI treats 409 as "refresh the
            // catalogue", which shows the real state instead of an error banner.
            throw new AppException(IntegrationsErrorCodes.ConnectionAlreadyActive);
        }

        IApiKeyValidator validator = _validatorFactory.Create(template.Code);

        ApiKeyValidationResult validationResult = await validator.ValidateAsync(
            request.ApiKey,
            request.ApiSecret,
            request.Settings,
            cancellationToken);

        if (!validationResult.IsValid)
        {
            throw new AppException(IntegrationsErrorCodes.ApiKeyValidationFailed, validationResult.ErrorMessage);
        }

        IChannelApiClient apiClient = _channelApiClientFactory.Create(template);

        AccountInfo? accountInfo = await apiClient.GetAccountInfoAsync(
            null,
            request.ApiKey,
            request.ApiSecret,
            request.Settings,
            cancellationToken);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        bool isNew = existing is null;

        // ChannelId is minted before the channel exists. Catalog inserts the row with exactly this
        // identifier when it consumes ConnectionProvisioningStartedEvent.
        Connection connection = existing ?? new Connection
        {
            Id = EntityId.New(),
            ChannelId = EntityId.New(),
            SystemChannelTemplateId = template.Id,
            Name = template.DisplayName,
            CreatedAt = now,
        };

        connection.ApiKey = request.ApiKey;
        connection.ApiSecret = request.ApiSecret;
        connection.Settings = request.Settings != null
            ? JsonSerializer.Serialize(request.Settings)
            : null;
        connection.CustomerName = accountInfo?.CustomerName;
        connection.CustomerLegalName = accountInfo?.LegalName;
        connection.CustomerInn = accountInfo?.Inn;
        connection.Status = ConnectionStatus.Provisioning;

        // A replaced key starts a new streak: answers about the old credential say nothing about
        // this one, and carrying them over would stop a fresh key on its first transient answer.
        connection.ConsecutiveCredentialRejections = 0;
        connection.UpdatedAt = now;

        if (isNew)
        {
            _connectionRepository.Add(connection);
        }

        await _connectionRepository.SaveChangesAsync(cancellationToken);

        await _eventPublisher.PublishAsync(
            new ConnectionProvisioningStartedEvent
            {
                ConnectionId = connection.Id,
                ChannelId = connection.ChannelId,
                SystemChannelTemplateId = template.Id,
                TemplateCode = template.Code,
                ChannelName = template.DisplayName,
            },
            cancellationToken);

        return new ConnectChannelResponse
        {
            ConnectionId = connection.Id,
            ChannelId = connection.ChannelId,
            State = CatalogCardState.Provisioning,
        };
    }
}
