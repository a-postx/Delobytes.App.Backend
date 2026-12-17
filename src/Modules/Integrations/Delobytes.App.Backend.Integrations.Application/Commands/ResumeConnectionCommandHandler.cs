using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Contracts.Errors;
using Delobytes.App.Backend.Integrations.Contracts.Events;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Integrations.Application.Commands;

/// <summary>
/// Resumes a paused connection. The stored key is reused, so the user re-enters nothing; a connection
/// whose provisioning failed is re-provisioned instead, because its channel may not exist yet.
/// </summary>
public class ResumeConnectionCommand : IRequest, IRequireRole
{
    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Manager, Role.Administrator };

    public Guid Id { get; set; }
}

public class ResumeConnectionCommandHandler : IRequestHandler<ResumeConnectionCommand>
{
    private readonly IConnectionRepository _connectionRepository;
    private readonly IJobScheduleRepository _scheduleRepository;
    private readonly IEventPublisher _eventPublisher;
    private readonly ILogger<ResumeConnectionCommandHandler> _logger;
    private readonly TimeProvider _timeProvider;

    public ResumeConnectionCommandHandler(
        IConnectionRepository connectionRepository,
        IJobScheduleRepository scheduleRepository,
        IEventPublisher eventPublisher,
        ILogger<ResumeConnectionCommandHandler> logger,
        TimeProvider timeProvider)
    {
        _connectionRepository = connectionRepository;
        _scheduleRepository = scheduleRepository;
        _eventPublisher = eventPublisher;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    public async Task Handle(ResumeConnectionCommand request, CancellationToken cancellationToken)
    {
        Connection? connection = await _connectionRepository
            .FindByIdWithTemplateAsync(request.Id, cancellationToken) ?? throw new AppException(IntegrationsErrorCodes.ConnectionNotFound);

        if (connection.Status == ConnectionStatus.Active)
        {
            // Idempotent: a second click after a lost response must not fail.
            return;
        }

        if (connection.Status == ConnectionStatus.Provisioning)
        {
            throw new AppException(
                IntegrationsErrorCodes.ConnectionStateConflict,
                "Подключение ещё устанавливается, дождитесь завершения.");
        }

        if (connection.Status == ConnectionStatus.CredentialsRejected)
        {
            // The stored key is the reason synchronization stopped; resuming it unchanged would fail
            // again on the next run. Replacing the key goes through the connect flow instead.
            throw new AppException(
                IntegrationsErrorCodes.ConnectionStateConflict,
                "Маркетплейс отклонил API-ключ. Обновите ключ, чтобы возобновить импорт.");
        }

        bool channelMustBeProvisioned = connection.Status == ConnectionStatus.Failed;

        connection.Status = channelMustBeProvisioned
            ? ConnectionStatus.Provisioning
            : ConnectionStatus.Active;
        connection.UpdatedAt = _timeProvider.GetUtcNow();

        await _connectionRepository.SaveChangesAsync(cancellationToken);

        if (channelMustBeProvisioned)
        {
            await _eventPublisher.PublishAsync(
                new ConnectionProvisioningStartedEvent
                {
                    ConnectionId = connection.Id,
                    ChannelId = connection.ChannelId,
                    SystemChannelTemplateId = connection.SystemChannelTemplateId,
                    TemplateCode = connection.SystemChannelTemplate?.Code ?? string.Empty,
                    ChannelName = connection.Name,
                },
                cancellationToken);

            _logger.LogInformation(
                "Resumed connection {ConnectionId}: re-provisioning its channel.",
                connection.Id);

            return;
        }

        int enabledSchedules = await _scheduleRepository.EnableForConnectionAsync(connection.Id, cancellationToken);

        // The provisioner is idempotent (AddMissingAsync), so this only adds the schedules that were
        // never created, e.g. when the connection was paused before its first tick.
        await _eventPublisher.PublishAsync(
            new ConnectionCreatedEvent
            {
                ConnectionId = connection.Id,
                ChannelId = connection.ChannelId,
                SystemChannelTemplateId = connection.SystemChannelTemplateId,
            },
            cancellationToken);

        _logger.LogInformation(
            "Resumed connection {ConnectionId}: enabled {ScheduleCount} schedule(s).",
            connection.Id,
            enabledSchedules);
    }
}
