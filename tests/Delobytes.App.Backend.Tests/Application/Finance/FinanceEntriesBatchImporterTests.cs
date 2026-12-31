using Delobytes.App.Backend.Finance.Application.Ingestion;
using Delobytes.App.Backend.Finance.Application.Journal;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Application.Projection;
using Delobytes.App.Backend.Finance.Contracts.Events;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using Delobytes.App.Backend.Integrations.Contracts.Events;
using Delobytes.App.Backend.Integrations.Contracts.Models;
using Delobytes.App.Backend.Tests.Application.Finance.Fakes;
using Delobytes.Testing;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Delobytes.App.Backend.Tests.Application.Finance;

/// <summary>
/// Tests for the finance ingestion path: the contract-to-domain mapping must be exhaustive, the
/// counters must describe what actually happened, and a redelivered batch must create nothing new.
/// </summary>
public class FinanceEntriesBatchImporterTests
{
    private static readonly Guid ChannelId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 8, 3, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Mapper_EveryContractEnumValue_HasAnExplicitMapping()
    {
        foreach (FinanceEntrySource value in Enum.GetValues<FinanceEntrySource>())
        {
            FinanceEntryMapper.MapSource(value).ToString().Should().Be(value.ToString());
        }

        foreach (FinanceEntryKind value in Enum.GetValues<FinanceEntryKind>())
        {
            FinanceEntryMapper.MapKind(value).ToString().Should().Be(value.ToString());
        }

        foreach (FinanceEntryType value in Enum.GetValues<FinanceEntryType>())
        {
            FinanceEntryMapper.MapType(value).ToString().Should().Be(value.ToString());
        }

        foreach (FinanceEntryDirection value in Enum.GetValues<FinanceEntryDirection>())
        {
            FinanceEntryMapper.MapDirection(value).ToString().Should().Be(value.ToString());
        }
    }

    [Fact]
    public void Mapper_UnmappedValue_Throws()
    {
        Action act = () => FinanceEntryMapper.MapType((FinanceEntryType)999);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task ProcessAsync_DuplicateAndNewEntry_ReportsBothCounters()
    {
        // Arrange
        InMemoryPnlJournalStore journal = new InMemoryPnlJournalStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();
        FinanceEntriesBatchImporter importer = CreateImporter(journal, publisher);

        journal.Entries.Add(new PnlEntry
        {
            Id = Guid.NewGuid(),
            Source = PnlSource.WbReport,
            ReportInstanceKey = "799692300:2026-08-03",
            ExternalEntryId = "rrd-1",
            ChannelId = ChannelId,
            ExternalLineId = "srid-1",
            ExternalProductId = "174371959",
            Kind = PnlEntryKind.Component,
            Type = PnlEntryType.Sale,
            Amount = 204m,
            Direction = PnlEntryDirection.Income,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 8, 1),
            PeriodFrom = new DateOnly(2026, 7, 27),
            PeriodTo = new DateOnly(2026, 8, 2),
        });

        FinanceEntriesBatchImportRequestedEvent message = new FinanceEntriesBatchImportRequestedEvent
        {
            JobRunId = Guid.NewGuid(),
            ChannelId = ChannelId,
            BatchId = Guid.NewGuid(),
            Entries = new List<ChannelFinanceEntrySnapshot>
            {
                Snapshot("799692300:2026-08-03", "rrd-1"),
                Snapshot("799692300:2026-08-03", "rrd-2"),
            },
        };

        // Act
        await importer.ProcessAsync(message, CancellationToken.None);

        // Assert
        FinanceEntriesBatchImportCompletedEvent completed = publisher.Events
            .OfType<FinanceEntriesBatchImportCompletedEvent>()
            .Should().ContainSingle().Subject;

        completed.Appended.Should().Be(1);
        completed.Duplicates.Should().Be(1);
        completed.Failed.Should().Be(0);
        journal.Entries.Should().HaveCount(2);
    }

    [Fact]
    public async Task ProcessAsync_PartialMappingFailure_StillPublishesTheCompletedEvent()
    {
        // Arrange
        InMemoryPnlJournalStore journal = new InMemoryPnlJournalStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();
        FinanceEntriesBatchImporter importer = CreateImporter(journal, publisher);

        ChannelFinanceEntrySnapshot invalid = Snapshot("799692300:2026-08-03", "rrd-1");
        invalid = invalid with { Type = (FinanceEntryType)999 };

        FinanceEntriesBatchImportRequestedEvent message = new FinanceEntriesBatchImportRequestedEvent
        {
            JobRunId = Guid.NewGuid(),
            ChannelId = ChannelId,
            BatchId = Guid.NewGuid(),
            Entries = new List<ChannelFinanceEntrySnapshot>
            {
                invalid,
                Snapshot("799692300:2026-08-03", "rrd-2"),
            },
        };

        // Act
        await importer.ProcessAsync(message, CancellationToken.None);

        // Assert
        FinanceEntriesBatchImportCompletedEvent completed = publisher.Events
            .OfType<FinanceEntriesBatchImportCompletedEvent>()
            .Should().ContainSingle().Subject;

        completed.Failed.Should().Be(1);
        completed.Appended.Should().Be(1);
    }

    [Fact]
    public async Task ProcessAsync_RedeliveredBatch_CreatesNoNewRows()
    {
        // Arrange
        InMemoryPnlJournalStore journal = new InMemoryPnlJournalStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();
        FinanceEntriesBatchImporter importer = CreateImporter(journal, publisher);

        FinanceEntriesBatchImportRequestedEvent message = new FinanceEntriesBatchImportRequestedEvent
        {
            JobRunId = Guid.NewGuid(),
            ChannelId = ChannelId,
            BatchId = Guid.NewGuid(),
            Entries = new List<ChannelFinanceEntrySnapshot> { Snapshot("799692300:2026-08-03", "rrd-1") },
        };

        // Act
        await importer.ProcessAsync(message, CancellationToken.None);
        int afterFirst = journal.Entries.Count;

        await importer.ProcessAsync(message, CancellationToken.None);

        // Assert
        afterFirst.Should().Be(1);
        journal.Entries.Should().HaveCount(1);

        publisher.Events.OfType<FinanceEntriesBatchImportCompletedEvent>()
            .Select(e => e.Appended)
            .Should().Equal(1, 0);
    }

    [Fact]
    public async Task ProcessAsync_SaleEntry_PublishesSaleDateCostRequest()
    {
        // Arrange
        InMemoryPnlJournalStore journal = new InMemoryPnlJournalStore();
        InMemoryOrderLineRefStore refs = new InMemoryOrderLineRefStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();
        FinanceEntriesBatchImporter importer = CreateImporter(journal, publisher, refs);

        Guid orderLineId = Guid.NewGuid();
        Guid channelProductId = Guid.NewGuid();
        refs.Refs[orderLineId] = new OrderLineRef
        {
            OrderLineId = orderLineId,
            OrderId = Guid.NewGuid(),
            ChannelId = ChannelId,
            ExternalOrderId = "order-1",
            ExternalLineId = "srid-1",
            ExternalProductId = "174371959",
            ChannelProductId = channelProductId,
            ProductId = Guid.NewGuid(),
            Quantity = 2,
            OrderDate = Now,
            Currency = "RUB",
            UpdatedAt = Now,
        };

        FinanceEntriesBatchImportRequestedEvent message = new FinanceEntriesBatchImportRequestedEvent
        {
            JobRunId = Guid.NewGuid(),
            ChannelId = ChannelId,
            BatchId = Guid.NewGuid(),
            Entries = new List<ChannelFinanceEntrySnapshot> { Snapshot("799692300:2026-08-03", "rrd-1") },
        };

        // Act
        await importer.ProcessAsync(message, CancellationToken.None);

        // Assert
        OrderLineSaleCostRequestedEvent request = publisher.Events
            .OfType<OrderLineSaleCostRequestedEvent>()
            .Should().ContainSingle().Subject;

        request.Lines.Should().ContainSingle();
        request.Lines[0].OrderLineId.Should().Be(orderLineId);
        request.Lines[0].ChannelId.Should().Be(ChannelId);
        request.Lines[0].ExternalProductId.Should().Be("174371959");
        request.Lines[0].ChannelProductId.Should().Be(channelProductId);
        request.Lines[0].Quantity.Should().Be(2);
        request.Lines[0].SaleDate.Should().Be(new DateOnly(2026, 8, 1));
    }

    [Fact]
    public async Task ProcessAsync_RecomputeFailsForOneLine_StillPublishesWithRecomputeFailedCounter()
    {
        // Arrange: the journal already carries a corrupted entry for the line (a payout typed as a
        // component), so PnlLineAggregator.Calculate throws once this line is recomputed. The
        // import of the new, valid entry must still succeed and still publish its completed event.
        InMemoryPnlJournalStore journal = new InMemoryPnlJournalStore();
        InMemoryOrderLineRefStore refs = new InMemoryOrderLineRefStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();
        FinanceEntriesBatchImporter importer = CreateImporter(journal, publisher, refs);

        Guid orderLineId = Guid.NewGuid();
        refs.Refs[orderLineId] = new OrderLineRef
        {
            OrderLineId = orderLineId,
            OrderId = Guid.NewGuid(),
            ChannelId = ChannelId,
            ExternalOrderId = "order-1",
            ExternalLineId = "srid-1",
            ExternalProductId = "174371959",
            Quantity = 1,
            OrderDate = Now,
            Currency = "RUB",
            UpdatedAt = Now,
        };

        journal.Entries.Add(new PnlEntry
        {
            Id = Guid.NewGuid(),
            Source = PnlSource.WbReport,
            ReportInstanceKey = "corrupt:1",
            ExternalEntryId = "rrd-corrupt",
            ChannelId = ChannelId,
            ExternalLineId = "srid-1",
            ExternalProductId = "174371959",
            Kind = PnlEntryKind.Component,
            Type = PnlEntryType.Payout,
            Amount = 50m,
            Direction = PnlEntryDirection.Income,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 8, 1),
            PeriodFrom = new DateOnly(2026, 7, 27),
            PeriodTo = new DateOnly(2026, 8, 2),
        });

        FinanceEntriesBatchImportRequestedEvent message = new FinanceEntriesBatchImportRequestedEvent
        {
            JobRunId = Guid.NewGuid(),
            ChannelId = ChannelId,
            BatchId = Guid.NewGuid(),
            Entries = new List<ChannelFinanceEntrySnapshot> { Snapshot("799692300:2026-08-03", "rrd-1") },
        };

        // Act
        await importer.ProcessAsync(message, CancellationToken.None);

        // Assert
        FinanceEntriesBatchImportCompletedEvent completed = publisher.Events
            .OfType<FinanceEntriesBatchImportCompletedEvent>()
            .Should().ContainSingle().Subject;

        completed.Appended.Should().Be(1);
        completed.RecomputeFailed.Should().Be(1);
    }

    [Fact]
    public async Task ProcessAsync_NewEntry_RecordsCheckpointOfTheDelivery()
    {
        // Arrange
        InMemoryPnlJournalStore journal = new InMemoryPnlJournalStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();
        InMemoryPnlFeedStateStore feedStore = new InMemoryPnlFeedStateStore();
        FinanceEntriesBatchImporter importer = CreateImporter(journal, publisher, feedStore: feedStore);

        Guid jobRunId = Guid.NewGuid();
        Guid connectionId = Guid.NewGuid();

        FinanceEntriesBatchImportRequestedEvent message = new FinanceEntriesBatchImportRequestedEvent
        {
            JobRunId = jobRunId,
            ConnectionId = connectionId,
            ChannelId = ChannelId,
            BatchId = Guid.NewGuid(),
            Entries = new List<ChannelFinanceEntrySnapshot>
            {
                Snapshot("799692300:2026-08-03", "rrd-1"),
            },
        };

        // Act
        await importer.ProcessAsync(message, CancellationToken.None);

        // Assert
        PnlFeedCheckpoint checkpoint = feedStore.Recorded.Should().ContainSingle().Subject;
        checkpoint.ChannelId.Should().Be(ChannelId);
        checkpoint.JobRunId.Should().Be(jobRunId);
        checkpoint.BatchCompletedAt.Should().Be(Now);
        checkpoint.Appended.Should().Be(1);
        checkpoint.Duplicates.Should().Be(0);
        checkpoint.Failed.Should().Be(0);
    }

    [Fact]
    public async Task ProcessAsync_DuplicateOnlyBatch_StillRecordsTheDelivery()
    {
        // Arrange
        InMemoryPnlJournalStore journal = new InMemoryPnlJournalStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();
        InMemoryPnlFeedStateStore feedStore = new InMemoryPnlFeedStateStore();
        FinanceEntriesBatchImporter importer = CreateImporter(journal, publisher, feedStore: feedStore);

        journal.Entries.Add(new PnlEntry
        {
            Id = Guid.NewGuid(),
            Source = PnlSource.WbReport,
            ReportInstanceKey = "799692300:2026-08-03",
            ExternalEntryId = "rrd-1",
            ChannelId = ChannelId,
            ExternalLineId = "srid-1",
            ExternalProductId = "174371959",
            Kind = PnlEntryKind.Component,
            Type = PnlEntryType.Sale,
            Amount = 204m,
            Direction = PnlEntryDirection.Income,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 8, 1),
            PeriodFrom = new DateOnly(2026, 7, 27),
            PeriodTo = new DateOnly(2026, 8, 2),
        });

        FinanceEntriesBatchImportRequestedEvent message = new FinanceEntriesBatchImportRequestedEvent
        {
            JobRunId = Guid.NewGuid(),
            ChannelId = ChannelId,
            BatchId = Guid.NewGuid(),
            Entries = new List<ChannelFinanceEntrySnapshot>
            {
                Snapshot("799692300:2026-08-03", "rrd-1"),
            },
        };

        // Act
        await importer.ProcessAsync(message, CancellationToken.None);

        // Assert
        // A report that delivered nothing new must still refresh the checkpoint: otherwise the age
        // of the data on the dashboard would keep growing after a successful re-sync.
        PnlFeedCheckpoint checkpoint = feedStore.Recorded.Should().ContainSingle().Subject;
        checkpoint.Appended.Should().Be(0);
        checkpoint.Duplicates.Should().Be(1);
    }

    [Fact]
    public async Task ProcessAsync_MappingFailure_CountsIntoTheCheckpoint()
    {
        // Arrange
        InMemoryPnlJournalStore journal = new InMemoryPnlJournalStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();
        InMemoryPnlFeedStateStore feedStore = new InMemoryPnlFeedStateStore();
        FinanceEntriesBatchImporter importer = CreateImporter(journal, publisher, feedStore: feedStore);

        ChannelFinanceEntrySnapshot invalid = Snapshot("799692300:2026-08-03", "rrd-1");
        invalid = invalid with { Type = (FinanceEntryType)999 };

        FinanceEntriesBatchImportRequestedEvent message = new FinanceEntriesBatchImportRequestedEvent
        {
            JobRunId = Guid.NewGuid(),
            ChannelId = ChannelId,
            BatchId = Guid.NewGuid(),
            Entries = new List<ChannelFinanceEntrySnapshot>
            {
                invalid,
                Snapshot("799692300:2026-08-03", "rrd-2"),
            },
        };

        // Act
        await importer.ProcessAsync(message, CancellationToken.None);

        // Assert
        PnlFeedCheckpoint checkpoint = feedStore.Recorded.Should().ContainSingle().Subject;
        checkpoint.Appended.Should().Be(1);
        checkpoint.Failed.Should().Be(1);
    }

    [Fact]
    public async Task ProcessAsync_PeriodExpenseBatch_StoresStorageAndIsIdempotent()
    {
        InMemoryPnlJournalStore journal = new InMemoryPnlJournalStore();
        InMemoryPnlExpenseStore expenses = new InMemoryPnlExpenseStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();
        FinanceEntriesBatchImporter importer = CreateImporter(journal, publisher, expenseStore: expenses);

        FinanceEntriesBatchImportRequestedEvent message = new FinanceEntriesBatchImportRequestedEvent
        {
            JobRunId = Guid.NewGuid(),
            ChannelId = ChannelId,
            BatchId = Guid.NewGuid(),
            PeriodExpenses = new List<ChannelPeriodExpenseSnapshot>
            {
                new ChannelPeriodExpenseSnapshot
                {
                    Source = FinanceEntrySource.WbReport,
                    ReportInstanceKey = "897771968:2026-11-09",
                    ExternalEntryId = "3137942088537",
                    CategoryCode = "storage",
                    Amount = 135.42m,
                    Direction = FinanceEntryDirection.Expense,
                    Currency = "RUB",
                    DocumentDate = new DateOnly(2026, 11, 8),
                    PeriodFrom = new DateOnly(2026, 11, 2),
                    PeriodTo = new DateOnly(2026, 11, 8),
                },
            },
        };

        await importer.ProcessAsync(message, CancellationToken.None);

        expenses.Entries.Should().ContainSingle();
        PnlExpenseEntry stored = expenses.Entries[0];
        stored.Source.Should().Be(PnlExpenseSource.WbReport);
        stored.ChannelId.Should().Be(ChannelId);
        stored.Amount.Should().Be(135.42m);
        stored.Direction.Should().Be(PnlEntryDirection.Expense);
        stored.ExternalEntryId.Should().Be("3137942088537");
        stored.ReportInstanceKey.Should().Be("897771968:2026-11-09");
        stored.PeriodFrom.Should().Be(new DateOnly(2026, 11, 2));
        stored.PeriodTo.Should().Be(new DateOnly(2026, 11, 8));

        PnlExpenseCategory category = expenses.Categories.Should().ContainSingle(c => c.Id == stored.CategoryId).Subject;
        category.Code.Should().Be("storage");
        category.Name.Should().Be("Хранение");

        FinanceEntriesBatchImportCompletedEvent first = publisher.Events
            .OfType<FinanceEntriesBatchImportCompletedEvent>()
            .Should().ContainSingle().Subject;
        first.Appended.Should().Be(1);
        first.Duplicates.Should().Be(0);
        first.Failed.Should().Be(0);

        await importer.ProcessAsync(message, CancellationToken.None);

        expenses.Entries.Should().ContainSingle();
        FinanceEntriesBatchImportCompletedEvent second = publisher.Events
            .OfType<FinanceEntriesBatchImportCompletedEvent>()
            .Last();
        second.Appended.Should().Be(0);
        second.Duplicates.Should().Be(1);
    }

    [Fact]
    public async Task ProcessAsync_PeriodExpenseSameInstanceCorrection_ReportsUpdatedNotSuperseded()
    {
        InMemoryPnlJournalStore journal = new InMemoryPnlJournalStore();
        InMemoryPnlExpenseStore expenses = new InMemoryPnlExpenseStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();
        FinanceEntriesBatchImporter importer = CreateImporter(journal, publisher, expenseStore: expenses);

        ChannelPeriodExpenseSnapshot original = new ChannelPeriodExpenseSnapshot
        {
            Source = FinanceEntrySource.WbReport,
            ReportInstanceKey = "897771968:2026-11-09",
            ExternalEntryId = "3137942088537",
            CategoryCode = "storage",
            Amount = 135.42m,
            Direction = FinanceEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 11, 8),
            PeriodFrom = new DateOnly(2026, 11, 2),
            PeriodTo = new DateOnly(2026, 11, 8),
        };

        await importer.ProcessAsync(
            new FinanceEntriesBatchImportRequestedEvent
            {
                JobRunId = Guid.NewGuid(),
                ChannelId = ChannelId,
                BatchId = Guid.NewGuid(),
                PeriodExpenses = new List<ChannelPeriodExpenseSnapshot> { original },
            },
            CancellationToken.None);

        await importer.ProcessAsync(
            new FinanceEntriesBatchImportRequestedEvent
            {
                JobRunId = Guid.NewGuid(),
                ChannelId = ChannelId,
                BatchId = Guid.NewGuid(),
                PeriodExpenses = new List<ChannelPeriodExpenseSnapshot>
                {
                    original with
                    {
                        Amount = 150m,
                        UnitNumber = "49136715",
                    },
                },
            },
            CancellationToken.None);

        expenses.Entries.Should().ContainSingle();
        expenses.Entries[0].Amount.Should().Be(150m);

        FinanceEntriesBatchImportCompletedEvent completed = publisher.Events
            .OfType<FinanceEntriesBatchImportCompletedEvent>()
            .Last();

        completed.Appended.Should().Be(0);
        completed.Superseded.Should().Be(0);
        completed.Updated.Should().Be(1);
        completed.Duplicates.Should().Be(0);
    }

    [Fact]
    public async Task ProcessAsync_OzonPenaltyWithoutUnitNumber_IsKeptAsSuspense()
    {
        // Arrange: Ozon returned a non-item fine without a posting number. The fact must reach
        // the journal instead of being rejected or silently dropped.
        InMemoryPnlJournalStore journal = new InMemoryPnlJournalStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();
        FinanceEntriesBatchImporter importer = CreateImporter(journal, publisher);

        ChannelFinanceEntrySnapshot penalty = Snapshot(string.Empty, "70577072532") with
        {
            Source = FinanceEntrySource.OzonAccrual,
            ExternalLineId = null,
            ExternalProductId = string.Empty,
            Type = FinanceEntryType.Penalty,
            Direction = FinanceEntryDirection.Expense,
            Amount = 72m,
            DocumentDate = new DateOnly(2026, 8, 1),
            PeriodFrom = new DateOnly(2026, 8, 1),
            PeriodTo = new DateOnly(2026, 8, 1),
        };

        FinanceEntriesBatchImportRequestedEvent message = new FinanceEntriesBatchImportRequestedEvent
        {
            JobRunId = Guid.NewGuid(),
            ChannelId = ChannelId,
            BatchId = Guid.NewGuid(),
            Entries = new List<ChannelFinanceEntrySnapshot> { penalty },
        };

        // Act
        await importer.ProcessAsync(message, CancellationToken.None);

        // Assert
        PnlEntry stored = journal.Entries.Should().ContainSingle().Subject;
        stored.Type.Should().Be(PnlEntryType.Penalty);
        stored.ExternalLineId.Should().BeNull();
        stored.ExternalOrderId.Should().BeNull();
        stored.Amount.Should().Be(72m);

        FinanceEntriesBatchImportCompletedEvent completed = publisher.Events
            .OfType<FinanceEntriesBatchImportCompletedEvent>()
            .Should().ContainSingle().Subject;
        completed.Appended.Should().Be(1);
        completed.Rejected.Should().Be(0);
        completed.Unattributed.Should().Be(1);
    }

    private static FinanceEntriesBatchImporter CreateImporter(
        InMemoryPnlJournalStore journal,
        RecordingFinanceEventPublisher publisher,
        InMemoryOrderLineRefStore? refs = null,
        InMemoryPnlFeedStateStore? feedStore = null,
        InMemoryPnlExpenseStore? expenseStore = null)
    {
        FixedTimeProvider timeProvider = new FixedTimeProvider(Now);
        refs ??= new InMemoryOrderLineRefStore();
        InMemoryOrderLineCostStore costs = new InMemoryOrderLineCostStore();
        InMemoryPnlLineStore lines = new InMemoryPnlLineStore();

        JournalAppender appender = new JournalAppender(
            journal,
            refs,
            timeProvider,
            NullLogger<JournalAppender>.Instance);

        PnlLineProjector projector = new PnlLineProjector(
            journal,
            refs,
            costs,
            new InMemoryPnlExpectationStore(),
            lines,
            timeProvider,
            NullLogger<PnlLineProjector>.Instance);

        SaleCostRequestPublisher saleCostRequests = new SaleCostRequestPublisher(
            lines,
            refs,
            costs,
            publisher);

        PeriodExpenseImporter periodExpenseImporter = new PeriodExpenseImporter(
            expenseStore ?? new InMemoryPnlExpenseStore(),
            timeProvider,
            NullLogger<PeriodExpenseImporter>.Instance);

        return new FinanceEntriesBatchImporter(
            appender,
            projector,
            saleCostRequests,
            periodExpenseImporter,
            feedStore ?? new InMemoryPnlFeedStateStore(),
            publisher,
            new StubTenantContext(),
            timeProvider,
            NullLogger<FinanceEntriesBatchImporter>.Instance);
    }

    private static ChannelFinanceEntrySnapshot Snapshot(string reportInstanceKey, string externalEntryId)
    {
        return new ChannelFinanceEntrySnapshot
        {
            Source = FinanceEntrySource.WbReport,
            ReportInstanceKey = reportInstanceKey,
            ExternalEntryId = externalEntryId,
            ExternalLineId = "srid-1",
            ExternalProductId = "174371959",
            Kind = FinanceEntryKind.Component,
            Type = FinanceEntryType.Sale,
            Amount = 204m,
            Direction = FinanceEntryDirection.Income,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 8, 1),
            PeriodFrom = new DateOnly(2026, 7, 27),
            PeriodTo = new DateOnly(2026, 8, 2),
        };
    }
}
