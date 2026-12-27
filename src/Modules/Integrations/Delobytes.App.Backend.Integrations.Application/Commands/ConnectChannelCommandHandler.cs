using System.Text.Json;
using Delobytes.App.Backend.Billing.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Integrations.Application.DTOs.Catalog;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Integrations.Application.Models;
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
    private readonly IIntegrationsTransactionFactory _transactionFactory;
    private readonly ITenantEntitlementsProvider _entitlementsProvider;
    private readonly ITenantContext _tenantContext;
    private readonly TimeProvider _timeProvider;

    public ConnectChannelCommandHandler(
        ISystemChannelTemplateRepository templateRepository,
        IConnectionRepository connectionRepository,
        IApiKeyValidatorFactory validatorFactory,
        IChannelApiClientFactory channelApiClientFactory,
        IEventPublisher eventPublisher,
        IIntegrationsTransactionFactory transactionFactory,
        ITenantEntitlementsProvider entitlementsProvider,
        ITenantContext tenantContext,
        TimeProvider timeProvider)
    {
        _templateRepository = templateRepository;
        _connectionRepository = connectionRepository;
        _validatorFactory = validatorFactory;
        _channelApiClientFactory = channelApiClientFactory;
        _eventPublisher = eventPublisher;
        _transactionFactory = transactionFactory;
        _entitlementsProvider = entitlementsProvider;
        _tenantContext = tenantContext;
        _timeProvider = timeProvider;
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

        // The non-secret half of the credential is already stored (the Ozon Client ID), so replacing
        // an expired key must not force the user to retype it: the request may carry only the key.
        Dictionary<string, string>? effectiveSettings = ConnectionSettings.Merge(
            existing?.Settings,
            request.Settings);

        ApiKeyValidationResult validationResult = await validator.ValidateAsync(
            request.ApiKey,
            request.ApiSecret,
            effectiveSettings,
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
            effectiveSettings,
            cancellationToken);

        // Validating key plus stored Client ID already proves the pair belongs together; this guard
        // covers the other error — a key from a different seller pasted into the replacement dialog,
        // which would otherwise rebind the channel and its history to another account.
        if (IsAnotherAccount(existing, accountInfo))
        {
            throw new AppException(
                IntegrationsErrorCodes.ApiKeyValidationFailed,
                $"Ключ выпущен для другого кабинета Ozon (ИНН {accountInfo!.Inn}). "
                + "Укажите Client ID этого кабинета, чтобы подключить другой кабинет, или создайте отдельное подключение.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        bool isNew = existing is null;
        Guid tenantId = _tenantContext.TenantId
            ?? throw new UnauthorizedAccessException("Пользователь не аутентифицирован.");

        Connection connection = existing ?? new Connection
        {
            Id = EntityId.New(),
            ChannelId = EntityId.New(),
            SystemChannelTemplateId = template.Id,
            Name = template.DisplayName,
            CreatedAt = now,
        };

        await using IIntegrationsTransaction transaction = await _transactionFactory.BeginAsync(cancellationToken);

        try
        {
            await _connectionRepository.LockConnectionQuotaAsync(tenantId, cancellationToken);

            bool wasCounted = existing is not null && existing.Status != ConnectionStatus.Failed;
            TenantEntitlements entitlements = await _entitlementsProvider.GetAsync(cancellationToken);

            if (!entitlements.HasServiceAccess)
            {
                throw new AppException(BillingErrorCodes.SubscriptionInactive);
            }

            if (entitlements.MaxConnections.HasValue && !wasCounted)
            {
                int connected = await _connectionRepository.CountConnectedAsync(cancellationToken);

                if (connected >= entitlements.MaxConnections.Value)
                {
                    throw new AppException(IntegrationsErrorCodes.ConnectionLimitReached);
                }
            }

            connection.ApiKey = request.ApiKey;
            connection.ApiSecret = request.ApiSecret;
            connection.Settings = effectiveSettings != null
                ? JsonSerializer.Serialize(effectiveSettings)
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
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }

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

    /// <summary>
    /// Tells whether the validated key belongs to a different seller than the stored one.
    /// </summary>
    /// <remarks>
    /// INN, not the legal name: the name is free text and the channel may report it differently from
    /// call to call. A seller with several cabinets under one legal entity is indistinguishable here,
    /// which is why the message still offers to enter the Client ID explicitly.
    /// </remarks>
    private static bool IsAnotherAccount(Connection? existing, AccountInfo? accountInfo)
    {
        return existing != null
            && !string.IsNullOrWhiteSpace(existing.CustomerInn)
            && !string.IsNullOrWhiteSpace(accountInfo?.Inn)
            && !string.Equals(existing.CustomerInn.Trim(), accountInfo!.Inn!.Trim(), StringComparison.Ordinal);
    }
}
