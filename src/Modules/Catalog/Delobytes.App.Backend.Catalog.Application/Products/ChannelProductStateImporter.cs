using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Integrations.Contracts.Events;
using Delobytes.App.Backend.Integrations.Contracts.Models;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Catalog.Application.Products;

/// <summary>
/// Applies a batch of channel-reported card states (archive, trash, visibility) to existing links.
/// A state never creates a product or changes card content: an unknown card is skipped and the
/// content import remains the only path that creates cards.
/// </summary>
public class ChannelProductStateImporter
{
    private readonly IChannelProductRepository _repository;
    private readonly IEventPublisher _eventPublisher;
    private readonly ILogger<ChannelProductStateImporter> _logger;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChannelProductStateImporter"/> class.
    /// </summary>
    /// <param name="repository">Repository of the channel-product links.</param>
    /// <param name="eventPublisher">Event publisher.</param>
    /// <param name="logger">Logger instance.</param>
    /// <param name="timeProvider">Clock source.</param>
    public ChannelProductStateImporter(
        IChannelProductRepository repository,
        IEventPublisher eventPublisher,
        ILogger<ChannelProductStateImporter> logger,
        TimeProvider timeProvider)
    {
        _repository = repository;
        _eventPublisher = eventPublisher;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Processes one batch of card states and reports its counters to the run aggregator.
    /// </summary>
    /// <param name="message">State batch.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task ImportAsync(ProductStateBatchRequestedEvent message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        ProductImportCounters counters = new ProductImportCounters();
        DateTimeOffset now = _timeProvider.GetUtcNow();

        List<string> externalProductIds = message.States
            .Select(state => state.ExternalProductId)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        IReadOnlyDictionary<string, ChannelProduct> links = await _repository
            .GetByExternalIdsAsync(message.ChannelId, externalProductIds, cancellationToken);

        foreach (ChannelProductState state in message.States)
        {
            try
            {
                if (!links.TryGetValue(state.ExternalProductId, out ChannelProduct? link))
                {
                    counters.Record(ImportStatus.Skipped);
                    continue;
                }

                bool changed = Apply(link, state, now);
                counters.Record(changed ? ImportStatus.Updated : ImportStatus.Skipped);
            }
            catch (Exception ex)
            {
                counters.RecordCardFailure(state.ExternalProductId, ex.Message);
                _logger.LogError(
                    ex,
                    "Failed to apply state {Status} to card ExternalProductId={ExternalProductId} in JobRun {JobRunId}",
                    state.Status,
                    state.ExternalProductId,
                    message.JobRunId);
            }
        }

        await _repository.SaveChangesAsync(cancellationToken);

        ProductBatchImportCompletedEvent completedEvent = new ProductBatchImportCompletedEvent
        {
            JobRunId = message.JobRunId,
            RecordsProcessed = counters.Processed,
            RecordsCreated = counters.Created,
            RecordsUpdated = counters.Updated,
            RecordsSkipped = counters.Skipped,
            RecordsFailed = counters.Failed,
            ErrorMessage = counters.ErrorMessage,
            IsLastBatch = false,
            TotalBatches = 0,
        };

        await _eventPublisher.PublishAsync(completedEvent, cancellationToken);

        _logger.LogInformation(
            "ChannelProductStateImporter completed batch. JobRunId={JobRunId}, Processed={Processed}, Updated={Updated}, Skipped={Skipped}, Failed={Failed}",
            message.JobRunId,
            counters.Processed,
            counters.Updated,
            counters.Skipped,
            counters.Failed);
    }

    private static bool Apply(ChannelProduct link, ChannelProductState state, DateTimeOffset now)
    {
        bool changed = false;

        if (!link.IsActive)
        {
            link.IsActive = true;
            changed = true;
        }

        if (link.Status != state.Status)
        {
            link.Status = state.Status;
            changed = true;
        }

        if (link.ExternalStatus != state.ExternalStatus)
        {
            link.ExternalStatus = state.ExternalStatus;
            changed = true;
        }

        link.LastSyncedAt = now;

        if (changed)
        {
            link.UpdatedAt = now;
        }

        return changed;
    }
}
