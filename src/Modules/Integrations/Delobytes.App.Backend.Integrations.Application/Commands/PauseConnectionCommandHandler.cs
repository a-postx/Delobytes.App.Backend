using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Contracts.Errors;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Integrations.Application.Commands;

/// <summary>
/// Pauses a connection: synchronization stops, the channel and its history stay, the key is kept so
/// resuming is one click. There is no separate "delete credentials" state — marketplace keys expire
/// on their own, and an expired connection is exactly an inactive one.
/// </summary>
public class PauseConnectionCommand : IRequest, IRequireRole
{
    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Manager, Role.Administrator };

    public Guid Id { get; set; }
}

public class PauseConnectionCommandHandler : IRequestHandler<PauseConnectionCommand>
{
    private readonly IConnectionRepository _connectionRepository;
    private readonly IJobScheduleRepository _scheduleRepository;
    private readonly ILogger<PauseConnectionCommandHandler> _logger;
    private readonly TimeProvider _timeProvider;

    public PauseConnectionCommandHandler(
        IConnectionRepository connectionRepository,
        IJobScheduleRepository scheduleRepository,
        ILogger<PauseConnectionCommandHandler> logger,
        TimeProvider timeProvider)
    {
        _connectionRepository = connectionRepository;
        _scheduleRepository = scheduleRepository;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    public async Task Handle(PauseConnectionCommand request, CancellationToken cancellationToken)
    {
        Connection? connection = await _connectionRepository
            .FindByIdWithTemplateAsync(request.Id, cancellationToken) ?? throw new AppException(IntegrationsErrorCodes.ConnectionNotFound);

        if (connection.Status != ConnectionStatus.Active)
        {
            throw new AppException(
                IntegrationsErrorCodes.ConnectionStateConflict,
                connection.Status == ConnectionStatus.Provisioning
                    ? "Подключение ещё устанавливается, дождитесь завершения."
                    : "Подключение уже отключено.");
        }

        connection.Status = ConnectionStatus.Inactive;
        connection.UpdatedAt = _timeProvider.GetUtcNow();

        await _connectionRepository.SaveChangesAsync(cancellationToken);

        int disabledSchedules = await _scheduleRepository.DisableForConnectionAsync(connection.Id, cancellationToken);

        _logger.LogInformation(
            "Paused connection {ConnectionId}: disabled {ScheduleCount} schedule(s), key kept for a one-click resume.",
            connection.Id,
            disabledSchedules);
    }
}
