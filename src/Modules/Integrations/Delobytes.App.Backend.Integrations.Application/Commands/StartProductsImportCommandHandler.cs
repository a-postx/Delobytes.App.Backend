using Delobytes.App.Backend.Billing.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Jobs;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Integrations.Application.Commands;

public class StartProductsImportCommand : IRequest<StartProductsImportResponse>, IRequireRole
{
    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Administrator };

    public Guid ConnectionId { get; set; }
}

public class StartProductsImportResponse
{
    public Guid JobRunId { get; set; }
}

public class StartProductsImportCommandHandler : IRequestHandler<StartProductsImportCommand, StartProductsImportResponse>
{
    private readonly IConnectionRepository _connectionRepository;
    private readonly ISyncCheckpointRepository _syncCheckpointRepository;
    private readonly JobRunStarter _jobRunStarter;
    private readonly IChannelJobTypeRegistry _jobTypeRegistry;
    private readonly ITenantEntitlementsProvider _entitlementsProvider;
    private readonly IUserContext _userContext;
    private readonly ILogger<StartProductsImportCommandHandler> _logger;
    private readonly TimeProvider _timeProvider;

    public StartProductsImportCommandHandler(
        IConnectionRepository connectionRepository,
        ISyncCheckpointRepository syncCheckpointRepository,
        JobRunStarter jobRunStarter,
        IChannelJobTypeRegistry jobTypeRegistry,
        ITenantEntitlementsProvider entitlementsProvider,
        IUserContext userContext,
        ILogger<StartProductsImportCommandHandler> logger,
        TimeProvider timeProvider)
    {
        _connectionRepository = connectionRepository;
        _syncCheckpointRepository = syncCheckpointRepository;
        _jobRunStarter = jobRunStarter;
        _jobTypeRegistry = jobTypeRegistry;
        _entitlementsProvider = entitlementsProvider;
        _userContext = userContext;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    public async Task<StartProductsImportResponse> Handle(
        StartProductsImportCommand request,
        CancellationToken cancellationToken)
    {
        TenantEntitlements entitlements = await _entitlementsProvider.GetAsync(cancellationToken);

        if (!entitlements.HasServiceAccess)
        {
            throw new AppException(BillingErrorCodes.SubscriptionInactive);
        }

        Connection? connection = await _connectionRepository
            .FindByIdWithTemplateAsync(request.ConnectionId, cancellationToken) ?? throw new AppException(IntegrationsErrorCodes.ConnectionNotFound);

        if (!connection.IsActive)
        {
            throw new AppException(IntegrationsErrorCodes.ConnectionInactive);
        }

        // The channel module, not this handler, decides which job type its products import runs as:
        // the same orchestration is served under a different type per channel.
        string? channelCode = connection.SystemChannelTemplate?.Code;

        IReadOnlyList<JobType> productsJobTypes = _jobTypeRegistry.GetJobTypes(
            channelCode,
            ChannelJobKind.ProductsImport);

        if (productsJobTypes.Count == 0)
        {
            throw new AppException(
                IntegrationsErrorCodes.ProductsImportNotSupported,
                $"Импорт карточек товаров не поддерживается для канала '{channelCode}'.");
        }

        if (productsJobTypes.Count > 1)
        {
            // Two products types for one channel is a registry design error: picking one would
            // silently create the wrong run type and break cancellation and dispatch for it.
            throw new AppException(
                IntegrationsErrorCodes.ChannelJobTypeAmbiguous,
                $"Канал '{channelCode}' объявляет несколько типов задач импорта товаров: " +
                $"{string.Join(", ", productsJobTypes)}.");
        }

        JobType productsJobType = productsJobTypes[0];

        JobRun jobRun = await _jobRunStarter.CreatePendingAsync(
            request.ConnectionId,
            productsJobType,
            _userContext.UserId,
            cancellationToken);

        // Bootstraps the watermark only on the very first run for this (ConnectionId, JobType):
        // an existing checkpoint already carries the real watermark from a previous run and
        // must not be reset back to the 30-day backfill window.
        SyncCheckpoint? checkpoint = await _syncCheckpointRepository
            .GetAsync(request.ConnectionId, productsJobType, cancellationToken);

        if (checkpoint == null)
        {
            await _syncCheckpointRepository.UpsertAsync(
                new SyncCheckpoint
                {
                    ConnectionId = request.ConnectionId,
                    JobType = productsJobType,
                    LastChangedAt = null,
                    LastSuccessAt = _timeProvider.GetUtcNow().AddDays(-30),
                    LastJobRunId = null,
                },
                cancellationToken);
        }

        _logger.LogInformation(
            "Создана задача импорта {JobRunId} для подключения {ConnectionId}; её запустит воркер",
            jobRun.Id,
            request.ConnectionId);

        return new StartProductsImportResponse
        {
            JobRunId = jobRun.Id,
        };
    }
}
