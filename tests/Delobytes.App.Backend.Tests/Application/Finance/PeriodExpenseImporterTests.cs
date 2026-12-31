using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Finance.Application.Ingestion;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using Delobytes.App.Backend.Integrations.Contracts.Models;
using Delobytes.App.Backend.Tests.Application.Finance.Fakes;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Delobytes.App.Backend.Tests.Application.Finance;

/// <summary>
/// Periodic expense import: contract mapping failures are counted per row, and a newer report
/// instance supersedes the stored row without losing its history.
/// </summary>
public class PeriodExpenseImporterTests
{
    private static readonly Guid ChannelId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public async Task ProcessAsync_InvalidSnapshots_AreCountedAsFailed()
    {
        InMemoryPnlExpenseStore store = new InMemoryPnlExpenseStore();
        PeriodExpenseImporter importer = CreateImporter(store);

        PnlExpenseImportResult result = await importer.ProcessAsync(
            ChannelId,
            new List<ChannelPeriodExpenseSnapshot>
            {
                Snapshot("1:2026-11-09", "rrd-1", "unknown", 10m, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 8)),
                Snapshot("1:2026-11-09", "rrd-2", FinanceExpenseCategoryCodes.Storage, -1m, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 8)),
                Snapshot("1:2026-11-09", "rrd-3", FinanceExpenseCategoryCodes.Storage, 10m, new DateOnly(2026, 11, 9), new DateOnly(2026, 11, 8)),
                Snapshot("1:2026-11-09", "", FinanceExpenseCategoryCodes.Storage, 10m, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 8)),
            },
            CancellationToken.None);

        result.Appended.Should().Be(0);
        result.Failed.Should().Be(4);
        store.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task ProcessAsync_OzonStorageSnapshot_MapsSourceAndReportKey()
    {
        InMemoryPnlExpenseStore store = new InMemoryPnlExpenseStore();
        PeriodExpenseImporter importer = CreateImporter(store);

        PnlExpenseImportResult result = await importer.ProcessAsync(
            ChannelId,
            new List<ChannelPeriodExpenseSnapshot>
            {
                new ChannelPeriodExpenseSnapshot
                {
                    Source = FinanceEntrySource.OzonAccrual,
                    ReportInstanceKey = "ozon",
                    ExternalEntryId = "54000586962",
                    CategoryCode = FinanceExpenseCategoryCodes.Storage,
                    Amount = 105.9m,
                    Direction = FinanceEntryDirection.Expense,
                    Currency = "RUB",
                    DocumentDate = new DateOnly(2026, 6, 16),
                    PeriodFrom = new DateOnly(2026, 6, 16),
                    PeriodTo = new DateOnly(2026, 6, 16),
                },
            },
            CancellationToken.None);

        result.Appended.Should().Be(1);
        store.Entries.Should().ContainSingle();
        PnlExpenseEntry stored = store.Entries[0];
        stored.Source.Should().Be(PnlExpenseSource.OzonAccrual);
        stored.ReportInstanceKey.Should().Be("ozon");
        stored.ExternalEntryId.Should().Be("54000586962");
        stored.DocumentDate.Should().Be(new DateOnly(2026, 6, 16));
        stored.PeriodFrom.Should().Be(new DateOnly(2026, 6, 16));
        stored.PeriodTo.Should().Be(new DateOnly(2026, 6, 16));

        PnlExpenseImportResult repeated = await importer.ProcessAsync(
            ChannelId,
            new List<ChannelPeriodExpenseSnapshot>
            {
                new ChannelPeriodExpenseSnapshot
                {
                    Source = FinanceEntrySource.OzonAccrual,
                    ReportInstanceKey = "ozon",
                    ExternalEntryId = "54000586962",
                    CategoryCode = FinanceExpenseCategoryCodes.Storage,
                    Amount = 105.9m,
                    Direction = FinanceEntryDirection.Expense,
                    Currency = "RUB",
                    DocumentDate = new DateOnly(2026, 6, 16),
                    PeriodFrom = new DateOnly(2026, 6, 16),
                    PeriodTo = new DateOnly(2026, 6, 16),
                },
            },
            CancellationToken.None);

        repeated.Duplicates.Should().Be(1);
        repeated.Appended.Should().Be(0);
        store.Entries.Should().ContainSingle();
        store.EnsureSystemDefaultsCalls.Should().Be(1);
    }

    [Fact]
    public async Task ProcessAsync_OzonAdvertisingSnapshot_PreservesCampaignAndSeedsCategory()
    {
        InMemoryPnlExpenseStore store = new InMemoryPnlExpenseStore();
        PeriodExpenseImporter importer = CreateImporter(store);

        PnlExpenseImportResult result = await importer.ProcessAsync(
            ChannelId,
            new List<ChannelPeriodExpenseSnapshot>
            {
                new ChannelPeriodExpenseSnapshot
                {
                    Source = FinanceEntrySource.OzonAccrual,
                    ReportInstanceKey = "ozon",
                    ExternalEntryId = "73795820501",
                    UnitNumber = "49136715",
                    CategoryCode = FinanceExpenseCategoryCodes.Advertising,
                    Amount = 288.46m,
                    Direction = FinanceEntryDirection.Expense,
                    Currency = "RUB",
                    DocumentDate = new DateOnly(2026, 12, 16),
                    PeriodFrom = new DateOnly(2026, 12, 16),
                    PeriodTo = new DateOnly(2026, 12, 16),
                },
            },
            CancellationToken.None);

        result.Appended.Should().Be(1);
        store.Entries.Should().ContainSingle();
        PnlExpenseEntry stored = store.Entries[0];
        stored.Source.Should().Be(PnlExpenseSource.OzonAccrual);
        stored.UnitNumber.Should().Be("49136715");
        stored.ExternalEntryId.Should().Be("73795820501");
        stored.CategoryId.Should().NotBeEmpty();

        PnlExpenseCategory category = store.Categories.Should()
            .ContainSingle(existing => existing.Id == stored.CategoryId).Subject;
        category.Code.Should().Be(FinanceExpenseCategoryCodes.Advertising);
        category.Name.Should().Be("Реклама");
        category.IsSystem.Should().BeTrue();
    }

    [Fact]
    public async Task ProcessAsync_NewerReportInstance_SupersedesOldRowAndKeepsBoth()
    {
        InMemoryPnlExpenseStore store = new InMemoryPnlExpenseStore();
        PeriodExpenseImporter importer = CreateImporter(store);

        PnlExpenseImportResult first = await importer.ProcessAsync(
            ChannelId,
            new List<ChannelPeriodExpenseSnapshot>
            {
                Snapshot("1:2026-11-09", "rrd-1", FinanceExpenseCategoryCodes.Storage, 100m, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 8)),
            },
            CancellationToken.None);

        first.Appended.Should().Be(1);

        PnlExpenseImportResult second = await importer.ProcessAsync(
            ChannelId,
            new List<ChannelPeriodExpenseSnapshot>
            {
                Snapshot("1:2026-11-16", "rrd-1", FinanceExpenseCategoryCodes.Storage, 150m, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 8)),
            },
            CancellationToken.None);

        second.Appended.Should().Be(1);
        second.Superseded.Should().Be(1);
        second.Duplicates.Should().Be(0);
        store.Entries.Should().HaveCount(2);

        PnlExpenseEntry oldEntry = store.Entries.Single(entry => entry.Amount == 100m);
        PnlExpenseEntry current = store.Entries.Single(entry => entry.Amount == 150m);
        oldEntry.SupersededByEntryId.Should().Be(current.Id);
        oldEntry.SupersededAt.Should().NotBeNull();
        current.SupersededByEntryId.Should().BeNull();

        PnlExpenseImportResult third = await importer.ProcessAsync(
            ChannelId,
            new List<ChannelPeriodExpenseSnapshot>
            {
                Snapshot("1:2026-11-16", "rrd-1", FinanceExpenseCategoryCodes.Storage, 150m, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 8)),
            },
            CancellationToken.None);

        third.Duplicates.Should().Be(1);
        store.Entries.Should().HaveCount(2);
    }

    [Fact]
    public async Task ProcessAsync_SameReportInstanceWithChangedValues_UpdatesRowInPlace()
    {
        InMemoryPnlExpenseStore store = new InMemoryPnlExpenseStore();
        PeriodExpenseImporter importer = CreateImporter(store);

        PnlExpenseImportResult first = await importer.ProcessAsync(
            ChannelId,
            new List<ChannelPeriodExpenseSnapshot>
            {
                Snapshot("1:2026-11-09", "rrd-1", FinanceExpenseCategoryCodes.Storage, 100m, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 8)),
            },
            CancellationToken.None);

        first.Appended.Should().Be(1);

        PnlExpenseImportResult second = await importer.ProcessAsync(
            ChannelId,
            new List<ChannelPeriodExpenseSnapshot>
            {
                Snapshot("1:2026-11-09", "rrd-1", FinanceExpenseCategoryCodes.Storage, 120m, new DateOnly(2026, 11, 8), new DateOnly(2026, 11, 8)) with
                {
                    UnitNumber = "49136715",
                },
            },
            CancellationToken.None);

        second.Appended.Should().Be(0);
        second.Superseded.Should().Be(0);
        second.Updated.Should().Be(1);
        second.Duplicates.Should().Be(0);
        store.Entries.Should().ContainSingle();

        PnlExpenseEntry current = store.Entries[0];
        current.Amount.Should().Be(120m);
        current.PeriodFrom.Should().Be(new DateOnly(2026, 11, 8));
        current.PeriodTo.Should().Be(new DateOnly(2026, 11, 8));
        current.UnitNumber.Should().Be("49136715");
        current.SupersededByEntryId.Should().BeNull();
        current.UpdatedAt.Should().NotBeNull();

        PnlExpenseImportResult repeated = await importer.ProcessAsync(
            ChannelId,
            new List<ChannelPeriodExpenseSnapshot>
            {
                Snapshot("1:2026-11-09", "rrd-1", FinanceExpenseCategoryCodes.Storage, 120m, new DateOnly(2026, 11, 8), new DateOnly(2026, 11, 8)) with
                {
                    UnitNumber = "49136715",
                },
            },
            CancellationToken.None);

        repeated.Appended.Should().Be(0);
        repeated.Superseded.Should().Be(0);
        repeated.Updated.Should().Be(0);
        repeated.Duplicates.Should().Be(1);
    }

    private static PeriodExpenseImporter CreateImporter(InMemoryPnlExpenseStore store)
    {
        return new PeriodExpenseImporter(
            store,
            TimeProvider.System,
            NullLogger<PeriodExpenseImporter>.Instance);
    }

    private static ChannelPeriodExpenseSnapshot Snapshot(
        string reportInstanceKey,
        string externalEntryId,
        string categoryCode,
        decimal amount,
        DateOnly periodFrom,
        DateOnly periodTo)
    {
        return new ChannelPeriodExpenseSnapshot
        {
            Source = FinanceEntrySource.WbReport,
            ReportInstanceKey = reportInstanceKey,
            ExternalEntryId = externalEntryId,
            CategoryCode = categoryCode,
            Amount = amount,
            Direction = FinanceEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = periodTo,
            PeriodFrom = periodFrom,
            PeriodTo = periodTo,
        };
    }
}
