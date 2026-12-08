using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Jobs;
using Delobytes.App.Backend.Integrations.Application.Orders;
using Delobytes.App.Backend.Integrations.Contracts.Events;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.Messaging.Consumers;
using Delobytes.App.Backend.Integrations.Infrastructure.Services;
using FluentAssertions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.Consumers;

/// <summary>
/// Tests for the orders batch-completed aggregator. Covers idempotent accumulation, the
/// TotalBatches gate that prevents finalising a multi-batch run on its first result, watermark
/// handling, and the MassTransit adapter's use of the batch's deterministic BatchId (not the
/// transport MessageId) as the idempotency key.
/// </summary>
public partial class ProcessOrdersBatchImportCompletedConsumerTests
{
    /// <summary>
    /// Fixed rather than DateTimeOffset.UtcNow, so assertions on the persisted watermark compare
    /// against a known value instead of "whatever time the test happened to run at".
    /// </summary>
    private static readonly DateTimeOffset FetchedMaxChangedAt = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<IJobRunRepository> _jobRunRepo = new();
    private readonly Mock<IJobCheckpointRepository> _jobCheckpointRepo = new();
    private readonly Mock<ISyncCheckpointRepository> _syncCheckpointRepo = new();
    private readonly Mock<IConnectionRepository> _connectionRepo = new();
    private readonly Mock<IEventPublisher> _eventPublisher = new();
    private readonly Mock<ILogger<OrdersImportFinisher>> _logger = new();
    private readonly Mock<ILogger<OrdersBatchAggregator>> _aggregatorLogger = new();

    private OrdersImportFinisher CreateConsumer()
    {
        BatchImportFinalizer finalizer = new BatchImportFinalizer(
            _jobRunRepo.Object,
            TimeProvider.System,
            NullLogger<BatchImportFinalizer>.Instance);

        OrdersImportWatermarkWriter watermarkWriter = new OrdersImportWatermarkWriter(
            _syncCheckpointRepo.Object,
            _connectionRepo.Object,
            TimeProvider.System,
            NullLogger<OrdersImportWatermarkWriter>.Instance);

        ImportRunCompletion completion = new ImportRunCompletion(
            _jobRunRepo.Object,
            finalizer,
            TimeProvider.System,
            NullLogger<ImportRunCompletion>.Instance);

        OrdersBatchAggregator aggregator = new OrdersBatchAggregator(
            _jobCheckpointRepo.Object,
            completion,
            watermarkWriter,
            _aggregatorLogger.Object);

        return new OrdersImportFinisher(
            aggregator,
            _eventPublisher.Object,
            _logger.Object);
    }

    private static JobRun BuildJobRun(JobStatus status = JobStatus.Running)
    {
        return new JobRun
        {
            Id = Guid.NewGuid(),
            ConnectionId = Guid.NewGuid(),
            JobType = JobType.WbOrdersImport,
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static OrdersBatchImportCompletedEvent BuildEvent(
        Guid jobRunId,
        int created = 3,
        int updated = 1,
        int skipped = 1,
        int failed = 0)
    {
        return new OrdersBatchImportCompletedEvent
        {
            JobRunId = jobRunId,
            BatchId = Guid.NewGuid(),
            Created = created,
            Updated = updated,
            Skipped = skipped,
            Failed = failed,
        };
    }

    private static JobRunBatchResultTotals BuildTotals(int created, int updated, int skipped, int failed, string? errors = null)
    {
        return new JobRunBatchResultTotals
        {
            TotalProcessed = created + updated + skipped + failed,
            TotalCreated = created,
            TotalUpdated = updated,
            TotalSkipped = skipped,
            TotalFailed = failed,
            CombinedErrors = errors,
        };
    }

    /// <summary>
    /// Arranges the threshold announced by the fetch-completed event, the checkpoint the orchestrator
    /// persists alongside it, and how many batch results are already stored, which together decide
    /// whether the aggregator finalises the run on this call. Defaults to a single-batch run (1 of 1)
    /// so every pre-existing test below, written when the aggregator finalised unconditionally,
    /// keeps the same outcome.
    /// </summary>
    private void SetupDefaults(JobRun jobRun, int totalBatches = 1, int recordedBatches = 1)
    {
        _jobRunRepo
            .Setup(r => r.GetByIdAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(jobRun);

        _jobRunRepo
            .Setup(r => r.BatchResultExistsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        _jobRunRepo
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        _jobRunRepo
            .Setup(r => r.TryUpdateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        _eventPublisher
            .Setup(p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        // The threshold lives on the JobRun, where the completion event writes it, and the
        // checkpoint below mirrors it the way the orchestrator persists it — the aggregator falls
        // back to that copy when a batch result overtakes the event.
        jobRun.ExpectedBatchCount = totalBatches;

        // TryFinalizeAsync re-reads the threshold instead of trusting the loaded instance, so the
        // stub has to follow the run — including tests that deliberately null the field.
        _jobRunRepo
            .Setup(r => r.GetExpectedBatchCountAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => jobRun.ExpectedBatchCount);

        _jobCheckpointRepo
            .Setup(r => r.GetByJobRunIdAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new JobCheckpoint
            {
                JobRunId = jobRun.Id,
                Payload = JsonSerializer.Serialize(new OrdersImportCheckpointPayload
                {
                    Phase = OrdersImportCheckpointPhase.FetchCompleted,
                    TotalBatches = totalBatches,
                    MaxChangedAt = FetchedMaxChangedAt,
                    WindowTo = DateTimeOffset.UtcNow,
                    PagesFetched = 1,
                    IsBackfill = false,
                }),
                UpdatedAt = DateTimeOffset.UtcNow,
            });

        _jobRunRepo
            .Setup(r => r.CountBatchResultsAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(recordedBatches);
    }

    /// <summary>
    /// Renders the Warning entries Moq recorded, so a test can assert what the aggregator treats as
    /// an anomaly. The state argument of ILogger.Log is a formatted log entry whose ToString is the
    /// message with placeholders substituted, which is what the assertions match against.
    /// </summary>
    private List<string> WarningMessages()
    {
        List<string> messages = new List<string>();

        CollectWarnings(_logger.Invocations, messages);
        CollectWarnings(_aggregatorLogger.Invocations, messages);

        return messages;
    }

    private static void CollectWarnings(IReadOnlyList<IInvocation> invocations, List<string> messages)
    {
        foreach (IInvocation invocation in invocations)
        {
            if (invocation.Method.Name != nameof(ILogger.Log))
            {
                continue;
            }

            if (invocation.Arguments.Count > 2
                && invocation.Arguments[0] is LogLevel level
                && level == LogLevel.Warning)
            {
                messages.Add(invocation.Arguments[2]?.ToString() ?? string.Empty);
            }
        }
    }

    private Connection SetupConnection(JobRun jobRun)
    {
        Connection connection = new Connection
        {
            Id = jobRun.ConnectionId,
            ChannelId = Guid.NewGuid(),
            Name = "Test",
            ApiKey = "key",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        _connectionRepo
            .Setup(r => r.FindByIdAsync(jobRun.ConnectionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(connection);

        _connectionRepo
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        return connection;
    }

    [Fact]
    public async Task ProcessAsync_JobRunNotFound_SkipsWithoutAction()
    {
        Guid jobRunId = Guid.NewGuid();

        _jobRunRepo
            .Setup(r => r.GetByIdAsync(jobRunId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((JobRun?)null);

        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(BuildEvent(jobRunId), Guid.NewGuid(), CancellationToken.None);

        _jobRunRepo.Verify(r => r.AddBatchResult(It.IsAny<JobRunBatchResult>()), Times.Never);
        _eventPublisher.Verify(
            p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ProcessAsync_DuplicateMessageId_SkipsWithoutAddingResult()
    {
        JobRun jobRun = BuildJobRun();
        Guid messageId = Guid.NewGuid();

        _jobRunRepo
            .Setup(r => r.GetByIdAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(jobRun);

        _jobRunRepo
            .Setup(r => r.BatchResultExistsAsync(messageId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(BuildEvent(jobRun.Id), messageId, CancellationToken.None);

        _jobRunRepo.Verify(r => r.AddBatchResult(It.IsAny<JobRunBatchResult>()), Times.Never);
        _jobRunRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ProcessAsync_DuplicateLastBatchRedeliveryAfterTerminal_RepublishesCompletedEvent()
    {
        JobRun jobRun = BuildJobRun(JobStatus.Success);
        jobRun.CompletedAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        Guid messageId = Guid.NewGuid();

        _jobRunRepo
            .Setup(r => r.GetByIdAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(jobRun);

        _jobRunRepo
            .Setup(r => r.BatchResultExistsAsync(messageId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        _eventPublisher
            .Setup(p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(BuildEvent(jobRun.Id), messageId, CancellationToken.None);

        _eventPublisher.Verify(
            p => p.PublishAsync(
                It.Is<OrdersImportCompletedEvent>(e => e.JobRunId == jobRun.Id),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ProcessAsync_FirstBatch_RecordsBatchResultAndAccumulatesCounters()
    {
        JobRun jobRun = BuildJobRun();
        Guid messageId = Guid.NewGuid();

        SetupDefaults(jobRun);
        SetupConnection(jobRun);

        _jobRunRepo
            .Setup(r => r.GetBatchResultTotalsAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildTotals(created: 3, updated: 1, skipped: 1, failed: 0));

        _syncCheckpointRepo
            .Setup(r => r.GetAsync(jobRun.ConnectionId, JobType.WbOrdersImport, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SyncCheckpoint?)null);

        _syncCheckpointRepo
            .Setup(r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(
            BuildEvent(jobRun.Id, created: 3, updated: 1, skipped: 1, failed: 0),
            messageId,
            CancellationToken.None);

        _jobRunRepo.Verify(r => r.AddBatchResult(It.IsAny<JobRunBatchResult>()), Times.Once);
        _jobRunRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);

        jobRun.RecordsCreated.Should().Be(3);
        jobRun.RecordsUpdated.Should().Be(1);
        jobRun.RecordsSkipped.Should().Be(1);
        jobRun.RecordsFailed.Should().Be(0);
        jobRun.Status.Should().Be(JobStatus.Success);
        jobRun.CompletedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ProcessAsync_BatchWithErrors_FinalisesAsFailedWithCombinedErrors()
    {
        JobRun jobRun = BuildJobRun();
        Guid messageId = Guid.NewGuid();

        SetupDefaults(jobRun);

        _jobRunRepo
            .Setup(r => r.GetBatchResultTotalsAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildTotals(created: 2, updated: 1, skipped: 0, failed: 2, errors: "Error 1; Error 2"));

        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(
            BuildEvent(jobRun.Id, created: 2, updated: 1, skipped: 0, failed: 2),
            messageId,
            CancellationToken.None);

        jobRun.Status.Should().Be(JobStatus.Failed);
        jobRun.Error.Should().Be("Error 1; Error 2");
        jobRun.RecordsFailed.Should().Be(2);
        jobRun.CompletedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ProcessAsync_SuccessfulCompletion_UpdatesSyncCheckpoint()
    {
        JobRun jobRun = BuildJobRun();
        Guid messageId = Guid.NewGuid();
        SyncCheckpoint? savedCheckpoint = null;

        SetupDefaults(jobRun);
        Connection connection = SetupConnection(jobRun);
        connection.ConsecutiveCredentialRejections = 1;

        _jobRunRepo
            .Setup(r => r.GetBatchResultTotalsAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildTotals(created: 3, updated: 1, skipped: 1, failed: 0));

        _syncCheckpointRepo
            .Setup(r => r.GetAsync(jobRun.ConnectionId, JobType.WbOrdersImport, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SyncCheckpoint?)null);

        _syncCheckpointRepo
            .Setup(r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()))
            .Callback<SyncCheckpoint, CancellationToken>((c, _) => savedCheckpoint = c)
            .Returns(Task.CompletedTask);

        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(BuildEvent(jobRun.Id), messageId, CancellationToken.None);

        savedCheckpoint.Should().NotBeNull();
        savedCheckpoint!.ConnectionId.Should().Be(jobRun.ConnectionId);
        savedCheckpoint.JobType.Should().Be(JobType.WbOrdersImport);
        savedCheckpoint.LastChangedAt.Should().Be(FetchedMaxChangedAt);
        savedCheckpoint.LastSuccessAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(5));
        savedCheckpoint.LastJobRunId.Should().Be(jobRun.Id);

        connection.LastSyncAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(5));
        connection.ConsecutiveCredentialRejections.Should().Be(
            0,
            "the channel answered, so an earlier rejection is not a streak any more");
    }

    [Fact]
    public async Task ProcessAsync_SuccessfulCompletion_PublishesOrdersImportCompletedEvent()
    {
        JobRun jobRun = BuildJobRun();
        Guid messageId = Guid.NewGuid();
        OrdersImportCompletedEvent? publishedEvent = null;

        SetupDefaults(jobRun);
        SetupConnection(jobRun);

        _jobRunRepo
            .Setup(r => r.GetBatchResultTotalsAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildTotals(created: 6, updated: 3, skipped: 1, failed: 0));

        _syncCheckpointRepo
            .Setup(r => r.GetAsync(jobRun.ConnectionId, JobType.WbOrdersImport, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SyncCheckpoint?)null);

        _syncCheckpointRepo
            .Setup(r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        _eventPublisher
            .Setup(p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()))
            .Callback<OrdersImportCompletedEvent, CancellationToken>((e, _) => publishedEvent = e)
            .Returns(Task.CompletedTask);

        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(
            BuildEvent(jobRun.Id, created: 6, updated: 3, skipped: 1, failed: 0),
            messageId,
            CancellationToken.None);

        publishedEvent.Should().NotBeNull();
        publishedEvent!.JobRunId.Should().Be(jobRun.Id);
        publishedEvent.TotalCreated.Should().Be(6);
        publishedEvent.TotalUpdated.Should().Be(3);
    }

    [Fact]
    public async Task ProcessAsync_FailedImport_DoesNotUpdateSyncCheckpoint()
    {
        JobRun jobRun = BuildJobRun();
        Guid messageId = Guid.NewGuid();

        SetupDefaults(jobRun);

        _jobRunRepo
            .Setup(r => r.GetBatchResultTotalsAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildTotals(created: 0, updated: 0, skipped: 0, failed: 5, errors: "Multiple errors"));

        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(
            BuildEvent(jobRun.Id, created: 0, updated: 0, skipped: 0, failed: 5),
            messageId,
            CancellationToken.None);

        jobRun.Status.Should().Be(JobStatus.Failed);

        _syncCheckpointRepo.Verify(
            r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()),
            Times.Never);

        _connectionRepo.Verify(
            r => r.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ProcessAsync_ConcurrentFinalisation_HandlesDbUpdateConcurrencyException()
    {
        JobRun jobRun = BuildJobRun();
        Guid messageId = Guid.NewGuid();

        SetupDefaults(jobRun);

        _jobRunRepo
            .Setup(r => r.GetBatchResultTotalsAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildTotals(created: 3, updated: 1, skipped: 1, failed: 0));

        _jobRunRepo
            .Setup(r => r.TryUpdateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(BuildEvent(jobRun.Id), messageId, CancellationToken.None);

        _syncCheckpointRepo.Verify(
            r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()),
            Times.Never,
            "checkpoint update is skipped when concurrent finalisation is detected");

        _eventPublisher.Verify(
            p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()),
            Times.Never,
            "completed event is skipped when concurrent finalisation is detected");
    }

    [Fact]
    public async Task ProcessAsync_ExistingCheckpoint_UpdatesWatermark()
    {
        JobRun jobRun = BuildJobRun();
        Guid messageId = Guid.NewGuid();
        DateTimeOffset oldWatermark = FetchedMaxChangedAt.AddHours(-2);
        SyncCheckpoint? savedCheckpoint = null;

        SetupDefaults(jobRun);
        SetupConnection(jobRun);

        _jobRunRepo
            .Setup(r => r.GetBatchResultTotalsAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildTotals(created: 3, updated: 1, skipped: 1, failed: 0));

        SyncCheckpoint existingCheckpoint = new SyncCheckpoint
        {
            Id = Guid.NewGuid(),
            ConnectionId = jobRun.ConnectionId,
            JobType = JobType.WbOrdersImport,
            LastChangedAt = oldWatermark,
            LastSuccessAt = DateTimeOffset.UtcNow.AddHours(-2),
            LastJobRunId = Guid.NewGuid(),
        };

        _syncCheckpointRepo
            .Setup(r => r.GetAsync(jobRun.ConnectionId, JobType.WbOrdersImport, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingCheckpoint);

        _syncCheckpointRepo
            .Setup(r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()))
            .Callback<SyncCheckpoint, CancellationToken>((c, _) => savedCheckpoint = c)
            .Returns(Task.CompletedTask);

        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(BuildEvent(jobRun.Id), messageId, CancellationToken.None);

        savedCheckpoint.Should().NotBeNull();
        savedCheckpoint!.Id.Should().Be(existingCheckpoint.Id);
        savedCheckpoint.LastChangedAt.Should().Be(FetchedMaxChangedAt);
        savedCheckpoint.LastChangedAt.Should().BeAfter(oldWatermark);
        savedCheckpoint.LastSuccessAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(5));
        savedCheckpoint.LastJobRunId.Should().Be(jobRun.Id);
    }

    [Fact]
    public async Task ProcessAsync_NotAllBatchesRecorded_DoesNotFinaliseJobRun()
    {
        // Regression test for the core defect: the aggregator used to finalise on the very first
        // batch result regardless of how many batches the orchestrator actually announced.
        JobRun jobRun = BuildJobRun();

        SetupDefaults(jobRun, totalBatches: 3, recordedBatches: 1);

        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(BuildEvent(jobRun.Id), Guid.NewGuid(), CancellationToken.None);

        _jobRunRepo.Verify(r => r.AddBatchResult(It.IsAny<JobRunBatchResult>()), Times.Once);

        jobRun.Status.Should().Be(JobStatus.Running);
        jobRun.CompletedAt.Should().BeNull();
        jobRun.RecordsCreated.Should().Be(0, "counters are an aggregate over every batch and must not be published partially");

        _jobRunRepo.Verify(r => r.TryUpdateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()), Times.Never);
        _jobRunRepo.Verify(r => r.GetBatchResultTotalsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _syncCheckpointRepo.Verify(r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()), Times.Never);
        _eventPublisher.Verify(
            p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ProcessAsync_ThreeBatches_FinalisesOnceOnLastRecordedResult()
    {
        JobRun jobRun = BuildJobRun();
        int recordedBatches = 0;

        SetupDefaults(jobRun, totalBatches: 3, recordedBatches: 0);
        SetupConnection(jobRun);

        // CountBatchResultsAsync must reflect the store's state at the moment each call checks it,
        // not a value fixed up front, otherwise this test could not tell "batch 2 of 3" from
        // "batch 3 of 3" the way the real repository does.
        _jobRunRepo
            .Setup(r => r.AddBatchResult(It.IsAny<JobRunBatchResult>()))
            .Callback(() => recordedBatches++);

        _jobRunRepo
            .Setup(r => r.CountBatchResultsAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => recordedBatches);

        _jobRunRepo
            .Setup(r => r.GetBatchResultTotalsAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildTotals(created: 25, updated: 0, skipped: 0, failed: 0));

        _syncCheckpointRepo
            .Setup(r => r.GetAsync(jobRun.ConnectionId, JobType.WbOrdersImport, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SyncCheckpoint?)null);

        _syncCheckpointRepo
            .Setup(r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(BuildEvent(jobRun.Id, created: 10, updated: 0, skipped: 0), Guid.NewGuid(), CancellationToken.None);
        jobRun.Status.Should().Be(JobStatus.Running, "batch 1 of 3");

        await consumer.ProcessAsync(BuildEvent(jobRun.Id, created: 10, updated: 0, skipped: 0), Guid.NewGuid(), CancellationToken.None);
        jobRun.Status.Should().Be(JobStatus.Running, "batch 2 of 3");

        await consumer.ProcessAsync(BuildEvent(jobRun.Id, created: 5, updated: 0, skipped: 0), Guid.NewGuid(), CancellationToken.None);

        jobRun.Status.Should().Be(JobStatus.Success);
        jobRun.RecordsCreated.Should().Be(25);
        jobRun.CompletedAt.Should().NotBeNull();

        _jobRunRepo.Verify(r => r.TryUpdateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()), Times.Once);
        _syncCheckpointRepo.Verify(r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()), Times.Once);
        _eventPublisher.Verify(
            p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ProcessAsync_BatchResultBeforeCompletionEvent_FinalisesFromCheckpoint()
    {
        JobRun jobRun = BuildJobRun();

        SetupDefaults(jobRun);
        SetupConnection(jobRun);

        // The normal ordering, not an anomaly: the orchestrator publishes batches mid-fetch and
        // announces the threshold only afterwards, so this batch result reaches the aggregator
        // before OrdersImportFetchCompletedEvent has written the threshold onto the JobRun.
        jobRun.ExpectedBatchCount = null;

        _jobRunRepo
            .Setup(r => r.GetBatchResultTotalsAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildTotals(created: 3, updated: 1, skipped: 1, failed: 0));

        _syncCheckpointRepo
            .Setup(r => r.GetAsync(jobRun.ConnectionId, JobType.WbOrdersImport, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SyncCheckpoint?)null);

        _syncCheckpointRepo
            .Setup(r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(BuildEvent(jobRun.Id), Guid.NewGuid(), CancellationToken.None);

        _jobRunRepo.Verify(r => r.AddBatchResult(It.IsAny<JobRunBatchResult>()), Times.Once);
        jobRun.Status.Should().Be(JobStatus.Success);
        jobRun.ExpectedBatchCount.Should().Be(1);
        _jobRunRepo.Verify(r => r.TryUpdateAsync(jobRun, It.IsAny<CancellationToken>()), Times.Once);
        _eventPublisher.Verify(
            p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()),
            Times.Once);
        WarningMessages().Should().BeEmpty();
    }

    [Fact]
    public async Task ProcessAsync_BatchResultBeforeFetchFinished_DoesNotFinalise()
    {
        JobRun jobRun = BuildJobRun();

        SetupDefaults(jobRun);

        // OrdersBatchPublisher.PublishUnitAsync persists the batch count accumulated so far with
        // IsFetchCompleted left false, so the threshold in this checkpoint is a running total of a
        // backfill that still has days to publish — not the final count.
        jobRun.ExpectedBatchCount = null;

        _jobCheckpointRepo
            .Setup(r => r.GetByJobRunIdAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new JobCheckpoint
            {
                JobRunId = jobRun.Id,
                Payload = JsonSerializer.Serialize(new OrdersImportCheckpointPayload
                {
                    Phase = OrdersImportCheckpointPhase.InProgress,
                    TotalBatches = 1,
                    MaxChangedAt = FetchedMaxChangedAt,
                    WindowTo = DateTimeOffset.UtcNow,
                    PagesFetched = 1,
                    IsBackfill = false,
                }),
                UpdatedAt = DateTimeOffset.UtcNow,
            });

        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(BuildEvent(jobRun.Id), Guid.NewGuid(), CancellationToken.None);

        _jobRunRepo.Verify(r => r.AddBatchResult(It.IsAny<JobRunBatchResult>()), Times.Once);
        jobRun.Status.Should().Be(JobStatus.Running);
        _jobRunRepo.Verify(r => r.TryUpdateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()), Times.Never);
        _eventPublisher.Verify(
            p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()),
            Times.Never);
        WarningMessages().Should().BeEmpty();
    }

    [Fact]
    public async Task ProcessAsync_NoCheckpointYet_DoesNotFinalise()
    {
        JobRun jobRun = BuildJobRun();

        SetupDefaults(jobRun);

        // The batch result overtook the orchestrator's first checkpoint write, so neither the
        // threshold nor the fetch outcome exists here.
        jobRun.ExpectedBatchCount = null;

        _jobCheckpointRepo
            .Setup(r => r.GetByJobRunIdAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync((JobCheckpoint?)null);

        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(BuildEvent(jobRun.Id), Guid.NewGuid(), CancellationToken.None);

        _jobRunRepo.Verify(r => r.AddBatchResult(It.IsAny<JobRunBatchResult>()), Times.Once);
        jobRun.Status.Should().Be(JobStatus.Running);
        _jobRunRepo.Verify(r => r.TryUpdateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()), Times.Never);
        _eventPublisher.Verify(
            p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()),
            Times.Never);
        WarningMessages().Should().BeEmpty();
    }

    [Fact]
    public async Task ProcessAsync_UnreadableCheckpointPayload_DoesNotFinaliseJobRun()
    {
        JobRun jobRun = BuildJobRun();

        SetupDefaults(jobRun);

        _jobCheckpointRepo
            .Setup(r => r.GetByJobRunIdAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new JobCheckpoint
            {
                JobRunId = jobRun.Id,
                Payload = "{not json",
                UpdatedAt = DateTimeOffset.UtcNow,
            });

        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(BuildEvent(jobRun.Id), Guid.NewGuid(), CancellationToken.None);

        jobRun.Status.Should().Be(JobStatus.Running);
        _jobRunRepo.Verify(r => r.TryUpdateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ProcessAsync_FetchedNothing_KeepsPreviousWatermark()
    {
        JobRun jobRun = BuildJobRun();
        DateTimeOffset previousWatermark = FetchedMaxChangedAt.AddHours(-2);
        SyncCheckpoint? savedCheckpoint = null;

        _jobRunRepo
            .Setup(r => r.GetByIdAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(jobRun);

        _jobRunRepo
            .Setup(r => r.BatchResultExistsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        _jobRunRepo
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        _jobRunRepo
            .Setup(r => r.TryUpdateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        _eventPublisher
            .Setup(p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        // MaxChangedAt=null models a delta run whose window genuinely contained no orders.
        OrdersImportCheckpointPayload payload = new OrdersImportCheckpointPayload
        {
            Phase = OrdersImportCheckpointPhase.FetchCompleted,
            TotalBatches = 1,
            MaxChangedAt = null,
            WindowTo = DateTimeOffset.UtcNow,
            PagesFetched = 1,
            IsBackfill = false,
        };

        jobRun.ExpectedBatchCount = 1;

        _jobRunRepo
            .Setup(r => r.GetExpectedBatchCountAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => jobRun.ExpectedBatchCount);

        _jobCheckpointRepo
            .Setup(r => r.GetByJobRunIdAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new JobCheckpoint
            {
                JobRunId = jobRun.Id,
                Payload = JsonSerializer.Serialize(payload),
                UpdatedAt = DateTimeOffset.UtcNow,
            });

        _jobRunRepo
            .Setup(r => r.CountBatchResultsAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        _jobRunRepo
            .Setup(r => r.GetBatchResultTotalsAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildTotals(created: 0, updated: 0, skipped: 0, failed: 0));

        SyncCheckpoint existingCheckpoint = new SyncCheckpoint
        {
            Id = Guid.NewGuid(),
            ConnectionId = jobRun.ConnectionId,
            JobType = JobType.WbOrdersImport,
            LastChangedAt = previousWatermark,
            LastSuccessAt = DateTimeOffset.UtcNow.AddHours(-2),
            LastJobRunId = Guid.NewGuid(),
        };

        _syncCheckpointRepo
            .Setup(r => r.GetAsync(jobRun.ConnectionId, JobType.WbOrdersImport, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingCheckpoint);

        _syncCheckpointRepo
            .Setup(r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()))
            .Callback<SyncCheckpoint, CancellationToken>((c, _) => savedCheckpoint = c)
            .Returns(Task.CompletedTask);

        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(BuildEvent(jobRun.Id, created: 0, updated: 0, skipped: 0), Guid.NewGuid(), CancellationToken.None);

        jobRun.Status.Should().Be(JobStatus.Success);
        savedCheckpoint.Should().NotBeNull();
        savedCheckpoint!.LastChangedAt.Should().Be(previousWatermark);
        savedCheckpoint.LastJobRunId.Should().Be(jobRun.Id);
    }

    [Fact]
    public async Task MassTransitAdapter_UsesBatchIdAsIdempotencyKey_NotTransportMessageId()
    {
        // Regression test: the adapter previously passed context.MessageId (fresh on every
        // redelivery) instead of context.Message.BatchId (deterministic per JobRun+batch index).
        // With MessageId, a redelivered batch would be recorded as an extra, distinct result and
        // could push CountBatchResultsAsync up to TotalBatches before the real last batch arrived.
        JobRun jobRun = BuildJobRun();
        Guid batchId = Guid.NewGuid();
        Guid transportMessageId = Guid.NewGuid();

        _jobRunRepo
            .Setup(r => r.GetByIdAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(jobRun);

        _jobRunRepo
            .Setup(r => r.BatchResultExistsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        _jobCheckpointRepo
            .Setup(r => r.GetByJobRunIdAsync(jobRun.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync((JobCheckpoint?)null);

        JobRunBatchResult? recorded = null;

        _jobRunRepo
            .Setup(r => r.AddBatchResult(It.IsAny<JobRunBatchResult>()))
            .Callback<JobRunBatchResult>(r => recorded = r);

        OrdersBatchImportCompletedEvent message = BuildEvent(jobRun.Id) with { BatchId = batchId };

        Mock<ConsumeContext<OrdersBatchImportCompletedEvent>> context = new Mock<ConsumeContext<OrdersBatchImportCompletedEvent>>();
        context.SetupGet(c => c.Message).Returns(message);
        context.SetupGet(c => c.MessageId).Returns(transportMessageId);
        context.SetupGet(c => c.CancellationToken).Returns(CancellationToken.None);

        OrdersBatchImportCompletedConsumer adapter =
            new OrdersBatchImportCompletedConsumer(CreateConsumer());

        await adapter.Consume(context.Object);

        _jobRunRepo.Verify(r => r.BatchResultExistsAsync(batchId, It.IsAny<CancellationToken>()), Times.Once);
        _jobRunRepo.Verify(r => r.BatchResultExistsAsync(transportMessageId, It.IsAny<CancellationToken>()), Times.Never);
        recorded.Should().NotBeNull();
        recorded!.MessageId.Should().Be(batchId);
    }

    private static OrdersImportFetchCompletedEvent BuildFetchCompletedEvent(
        Guid jobRunId,
        int totalBatches,
        DateTimeOffset? maxChangedAt = null,
        bool isBackfill = false)
    {
        return new OrdersImportFetchCompletedEvent
        {
            JobRunId = jobRunId,
            ConnectionId = Guid.NewGuid(),
            TotalBatches = totalBatches,
            MaxChangedAt = maxChangedAt,
            WindowTo = DateTimeOffset.UtcNow,
            IsBackfill = isBackfill,
            IsBackfillCompleted = false,
            PagesFetched = 1,
        };
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ProcessAsync_FetchUnfinishedAtAnyRecordedCount_DoesNotFinalise(int recorded)
    {
        JobRun run = BuildJobRun();
        SetupDefaults(run, totalBatches: 1, recordedBatches: recorded);
        run.ExpectedBatchCount = null;

        // A backfill that has published one day out of many: the checkpoint carries the running
        // batch count with IsFetchCompleted left false, so no recorded count can settle the run.
        _jobCheckpointRepo
            .Setup(r => r.GetByJobRunIdAsync(run.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new JobCheckpoint
            {
                JobRunId = run.Id,
                Payload = JsonSerializer.Serialize(new OrdersImportCheckpointPayload
                {
                    Phase = OrdersImportCheckpointPhase.InProgress,
                    TotalBatches = 1,
                    MaxChangedAt = FetchedMaxChangedAt,
                    WindowTo = DateTimeOffset.UtcNow,
                    PagesFetched = 1,
                    IsBackfill = false,
                }),
                UpdatedAt = DateTimeOffset.UtcNow,
            });

        OrdersBatchImportCompletedEvent message = BuildEvent(run.Id);

        await CreateConsumer().ProcessAsync(message, message.BatchId, CancellationToken.None);

        run.Status.Should().Be(JobStatus.Running);
        run.CompletedAt.Should().BeNull();
        _jobRunRepo.Verify(r => r.TryUpdateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()), Times.Never);
        _syncCheckpointRepo.Verify(r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()), Times.Never);
        _eventPublisher.Verify(p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ProcessAsync_FetchFinishedButCheckpointCountHigher_DoesNotFinaliseEarly()
    {
        JobRun run = BuildJobRun();
        SetupDefaults(run, totalBatches: 3, recordedBatches: 1);
        run.ExpectedBatchCount = null;
        _jobRunRepo.Setup(r => r.GetBatchResultTotalsAsync(run.Id, It.IsAny<CancellationToken>())).ReturnsAsync(BuildTotals(2, 0, 0, 0));
        OrdersBatchImportCompletedEvent message = BuildEvent(run.Id);

        await CreateConsumer().ProcessAsync(message, message.BatchId, CancellationToken.None);

        // The checkpoint is authoritative once the fetch finished: three batches were announced and
        // only one result is stored, so the remaining two are still in flight.
        run.Status.Should().Be(JobStatus.Running);
        run.CompletedAt.Should().BeNull();
        _jobRunRepo.Verify(r => r.TryUpdateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()), Times.Never);
        _syncCheckpointRepo.Verify(r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ProcessAsync_CompletionEventArrivesAfterFinalisationFromCheckpoint_DoesNotFinaliseTwice()
    {
        JobRun run = BuildJobRun();
        SetupDefaults(run, totalBatches: 1, recordedBatches: 1);
        SetupConnection(run);
        run.ExpectedBatchCount = null;
        _jobRunRepo.Setup(r => r.GetBatchResultTotalsAsync(run.Id, It.IsAny<CancellationToken>())).ReturnsAsync(BuildTotals(3, 1, 1, 0));
        OrdersBatchImportCompletedEvent batchMessage = BuildEvent(run.Id);
        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessAsync(batchMessage, batchMessage.BatchId, CancellationToken.None);
        run.Status.Should().Be(JobStatus.Success, "the checkpoint announced the only batch of this run");

        await consumer.ProcessFetchCompletedAsync(BuildFetchCompletedEvent(run.Id, totalBatches: 1), CancellationToken.None);

        run.Status.Should().Be(JobStatus.Success);
        _jobRunRepo.Verify(r => r.TryUpdateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()), Times.Once);
        _syncCheckpointRepo.Verify(r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()), Times.Once);
        _eventPublisher.Verify(
            p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2),
            "the late completion event finalises nothing but still nudges downstream consumers");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ProcessAsync_TerminalResultInAnyPosition_FinalisesOnlyAfterAllResults(int terminalPosition)
    {
        JobRun run = BuildJobRun();
        SetupDefaults(run, totalBatches: 3);
        int recorded = 0;
        _jobRunRepo.Setup(r => r.CountBatchResultsAsync(run.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => recorded);
        _jobRunRepo.Setup(r => r.GetBatchResultTotalsAsync(run.Id, It.IsAny<CancellationToken>())).ReturnsAsync(BuildTotals(2, 0, 0, 0));
        OrdersImportFinisher consumer = CreateConsumer();

        for (int index = 0; index < 3; index++)
        {
            OrdersBatchImportCompletedEvent message = BuildEvent(run.Id, created: index == terminalPosition ? 0 : 1, updated: 0, skipped: 0);
            recorded++;
            await consumer.ProcessAsync(message, message.BatchId, CancellationToken.None);
            if (index < 2)
            {
                run.Status.Should().Be(JobStatus.Running);
                _jobRunRepo.Verify(r => r.TryUpdateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()), Times.Never);
            }
        }

        run.Status.Should().Be(JobStatus.Success);
        run.RecordsCreated.Should().Be(2);
        _jobRunRepo.Verify(r => r.TryUpdateAsync(run, It.IsAny<CancellationToken>()), Times.Once);
        _syncCheckpointRepo.Verify(r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()), Times.Once);
        _eventPublisher.Verify(p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ProcessAsync_LegacyJsonPayloadWithoutBatchCount_StillFinalisesOnJobRunThreshold()
    {
        JobRun run = BuildJobRun();
        SetupDefaults(run);
        _jobRunRepo.Setup(r => r.GetBatchResultTotalsAsync(run.Id, It.IsAny<CancellationToken>())).ReturnsAsync(BuildTotals(3, 1, 1, 0));
        _jobCheckpointRepo.Setup(r => r.GetByJobRunIdAsync(run.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new JobCheckpoint
        {
            JobRunId = run.Id,
            Payload = "{\"TotalBatches\":1}",
        });
        OrdersBatchImportCompletedEvent message = BuildEvent(run.Id);

        await CreateConsumer().ProcessAsync(message, message.BatchId, CancellationToken.None);

        run.Status.Should().Be(JobStatus.Success);
        _jobRunRepo.Verify(r => r.TryUpdateAsync(run, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ProcessFetchCompletedAsync_BeforeAllBatchResults_RecordsThresholdAndWaits()
    {
        JobRun run = BuildJobRun();
        SetupDefaults(run, totalBatches: 3, recordedBatches: 1);
        run.ExpectedBatchCount = null;

        await CreateConsumer().ProcessFetchCompletedAsync(
            BuildFetchCompletedEvent(run.Id, totalBatches: 3),
            CancellationToken.None);

        run.ExpectedBatchCount.Should().Be(3);
        run.Status.Should().Be(JobStatus.Running);
        run.CompletedAt.Should().BeNull();
        _jobRunRepo.Verify(r => r.TryUpdateAsync(run, It.IsAny<CancellationToken>()), Times.Once);
        _eventPublisher.Verify(
            p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ProcessFetchCompletedAsync_AfterAllBatchResults_FinalisesImmediately()
    {
        JobRun run = BuildJobRun();
        SetupDefaults(run, totalBatches: 2, recordedBatches: 2);
        SetupConnection(run);
        run.ExpectedBatchCount = null;
        _jobRunRepo.Setup(r => r.GetBatchResultTotalsAsync(run.Id, It.IsAny<CancellationToken>())).ReturnsAsync(BuildTotals(4, 1, 0, 0));

        await CreateConsumer().ProcessFetchCompletedAsync(
            BuildFetchCompletedEvent(run.Id, totalBatches: 2),
            CancellationToken.None);

        run.Status.Should().Be(JobStatus.Success);
        run.RecordsCreated.Should().Be(4);
        run.CompletedAt.Should().NotBeNull();
        _syncCheckpointRepo.Verify(r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()), Times.Once);
        _eventPublisher.Verify(
            p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ProcessFetchCompletedAsync_ArrivingTwice_DoesNotDoubleCount()
    {
        JobRun run = BuildJobRun();
        SetupDefaults(run, totalBatches: 1, recordedBatches: 1);
        SetupConnection(run);
        run.ExpectedBatchCount = null;
        _jobRunRepo.Setup(r => r.GetBatchResultTotalsAsync(run.Id, It.IsAny<CancellationToken>())).ReturnsAsync(BuildTotals(2, 0, 0, 0));
        OrdersImportFetchCompletedEvent message = BuildFetchCompletedEvent(run.Id, totalBatches: 1);
        OrdersImportFinisher consumer = CreateConsumer();

        await consumer.ProcessFetchCompletedAsync(message, CancellationToken.None);
        await consumer.ProcessFetchCompletedAsync(message, CancellationToken.None);

        run.RecordsCreated.Should().Be(2);
        _jobRunRepo.Verify(r => r.TryUpdateAsync(run, It.IsAny<CancellationToken>()), Times.Exactly(2));
        _syncCheckpointRepo.Verify(r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()), Times.Once);
        _eventPublisher.Verify(
            p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2),
            "the redelivered completion event must still nudge downstream consumers");
    }

    [Fact]
    public async Task ProcessFetchCompletedAsync_ThresholdAlreadySet_DoesNotRewriteJobRun()
    {
        JobRun run = BuildJobRun();
        SetupDefaults(run, totalBatches: 3, recordedBatches: 1);

        await CreateConsumer().ProcessFetchCompletedAsync(
            BuildFetchCompletedEvent(run.Id, totalBatches: 3),
            CancellationToken.None);

        run.ExpectedBatchCount.Should().Be(3);
        run.Status.Should().Be(JobStatus.Running);
        _jobRunRepo.Verify(r => r.TryUpdateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ProcessFetchCompletedAsync_ConcurrentBatchResultFinalisedFirst_SteersAside()
    {
        JobRun run = BuildJobRun();
        SetupDefaults(run, totalBatches: 2, recordedBatches: 2);
        SetupConnection(run);
        run.ExpectedBatchCount = null;
        _jobRunRepo.Setup(r => r.GetBatchResultTotalsAsync(run.Id, It.IsAny<CancellationToken>())).ReturnsAsync(BuildTotals(5, 0, 0, 0));
        _jobRunRepo
            .Setup(r => r.TryUpdateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        await CreateConsumer().ProcessFetchCompletedAsync(
            BuildFetchCompletedEvent(run.Id, totalBatches: 2),
            CancellationToken.None);

        _syncCheckpointRepo.Verify(
            r => r.UpsertAsync(It.IsAny<SyncCheckpoint>(), It.IsAny<CancellationToken>()),
            Times.Never,
            "the batch result that won the row version already wrote the watermark");
        _eventPublisher.Verify(
            p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()),
            Times.Never,
            "the winning finalisation published the completed event");
    }

    [Fact]
    public async Task HealthyOrdering_BatchBeforeFetchCompleted_ProducesNoWarning()
    {
        // The production ordering, reproduced step by step: a delta run publishes its only batch
        // mid-fetch, so the batch result is consumed while the checkpoint still says the fetch is
        // unfinished and before the completion event has written the threshold. Neither delivery
        // may log a warning — this is the shape of a healthy run, and treating it as an anomaly
        // left the warning firing twice an hour forever.
        JobRun run = BuildJobRun();
        SetupDefaults(run, totalBatches: 1, recordedBatches: 1);
        SetupConnection(run);
        run.ExpectedBatchCount = null;
        _jobRunRepo.Setup(r => r.GetBatchResultTotalsAsync(run.Id, It.IsAny<CancellationToken>())).ReturnsAsync(BuildTotals(3, 1, 1, 0));

        // OrdersBatchPublisher.PublishUnitAsync writes this checkpoint after publishing the batch,
        // and FinishCompletedAsync overwrites it once the fetch is over.
        OrdersImportCheckpointPayload fetched = new OrdersImportCheckpointPayload
        {
            Phase = OrdersImportCheckpointPhase.InProgress,
            TotalBatches = 1,
            MaxChangedAt = FetchedMaxChangedAt,
            WindowTo = DateTimeOffset.UtcNow,
            PagesFetched = 1,
            IsBackfill = false,
        };

        _jobCheckpointRepo
            .Setup(r => r.GetByJobRunIdAsync(run.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new JobCheckpoint
            {
                JobRunId = run.Id,
                Payload = JsonSerializer.Serialize(fetched),
                UpdatedAt = DateTimeOffset.UtcNow,
            });

        OrdersImportFinisher consumer = CreateConsumer();
        OrdersBatchImportCompletedEvent batchMessage = BuildEvent(run.Id);

        await consumer.ProcessAsync(batchMessage, batchMessage.BatchId, CancellationToken.None);

        run.Status.Should().Be(JobStatus.Running, "the fetch outcome is not known when the batch result arrives");

        fetched = fetched with { Phase = OrdersImportCheckpointPhase.FetchCompleted };

        await consumer.ProcessFetchCompletedAsync(BuildFetchCompletedEvent(run.Id, totalBatches: 1), CancellationToken.None);

        run.Status.Should().Be(JobStatus.Success);
        run.RecordsCreated.Should().Be(3);
        WarningMessages().Should().BeEmpty();
    }

    [Fact]
    public async Task ProcessFetchCompletedAsync_ZeroBatches_FinalisesAsSuccessWithoutBatches()
    {
        JobRun run = BuildJobRun();
        SetupDefaults(run, totalBatches: 0, recordedBatches: 0);
        SetupConnection(run);
        run.ExpectedBatchCount = null;
        _jobRunRepo.Setup(r => r.GetBatchResultTotalsAsync(run.Id, It.IsAny<CancellationToken>())).ReturnsAsync(BuildTotals(0, 0, 0, 0));

        await CreateConsumer().ProcessFetchCompletedAsync(
            BuildFetchCompletedEvent(run.Id, totalBatches: 0),
            CancellationToken.None);

        run.Status.Should().Be(JobStatus.Success);
        run.RecordsCreated.Should().Be(0);
        _eventPublisher.Verify(
            p => p.PublishAsync(It.IsAny<OrdersImportCompletedEvent>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
