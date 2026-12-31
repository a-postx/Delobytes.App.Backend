using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using Delobytes.App.Backend.Finance.Infrastructure.Persistence;
using Delobytes.App.Backend.Finance.Infrastructure.Persistence.Stores;
using Delobytes.App.Backend.Postgres.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Delobytes.App.Backend.Postgres.Tests;

/// <summary>
/// Periodic expense store on real PostgreSQL: the partial unique index keeps one current row per
/// imported fact, superseding preserves history, paging is stable and category names are unique
/// without regard to case.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class PnlExpenseStoreTests : PostgresTestBase
{
    public PnlExpenseStoreTests(PostgresFixture fixture)
        : base(fixture)
    {
    }

    [Fact]
    public async Task ImportEntries_NewerReportInstance_SupersedesAndKeepsHistory()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();
        Guid channelId = Guid.NewGuid();
        Guid categoryId;

        await using (FinanceDbContext seedContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            PnlExpenseStore store = new PnlExpenseStore(seedContext, TimeProvider.System);
            IReadOnlyList<PnlExpenseCategory> categories = await store.GetCategoriesAsync(true, cancellationToken);
            categoryId = categories.Single(category => category.Code == FinanceExpenseCategoryCodes.Storage).Id;

            PnlExpenseImportResult first = await store.ImportEntriesAsync(
                new[] { ImportedEntry(channelId, categoryId, "rrd-1", "1:2026-11-09", 100m) },
                cancellationToken);

            first.Appended.Should().Be(1);
        }

        Guid newEntryId;

        await using (FinanceDbContext updateContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            PnlExpenseStore store = new PnlExpenseStore(updateContext, TimeProvider.System);
            PnlExpenseImportResult second = await store.ImportEntriesAsync(
                new[] { ImportedEntry(channelId, categoryId, "rrd-1", "1:2026-11-16", 150m) },
                cancellationToken);

            second.Appended.Should().Be(1);
            second.Superseded.Should().Be(1);
            second.Updated.Should().Be(0);
            second.Duplicates.Should().Be(0);
        }

        await using (FinanceDbContext verifyContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            List<PnlExpenseEntry> rows = await verifyContext.PnlExpenseEntries
                .Where(entry => entry.ExternalEntryId == "rrd-1")
                .ToListAsync(cancellationToken);

            rows.Should().HaveCount(2);
            PnlExpenseEntry oldRow = rows.Single(entry => entry.Amount == 100m);
            PnlExpenseEntry currentRow = rows.Single(entry => entry.Amount == 150m);
            newEntryId = currentRow.Id;

            oldRow.SupersededByEntryId.Should().Be(newEntryId);
            oldRow.SupersededAt.Should().NotBeNull();
            currentRow.SupersededByEntryId.Should().BeNull();

            PnlExpenseStore store = new PnlExpenseStore(verifyContext, TimeProvider.System);
            PnlExpenseImportResult third = await store.ImportEntriesAsync(
                new[] { ImportedEntry(channelId, categoryId, "rrd-1", "1:2026-11-16", 150m) },
                cancellationToken);

            third.Duplicates.Should().Be(1);
        }
    }

    [Fact]
    public async Task ImportEntries_SameReportInstanceWithCorrectedPeriod_UpdatesCurrentRow()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();
        Guid channelId = Guid.NewGuid();
        Guid categoryId;

        await using (FinanceDbContext seedContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            PnlExpenseStore store = new PnlExpenseStore(seedContext, TimeProvider.System);
            categoryId = (await store.GetCategoriesAsync(true, cancellationToken))
                .Single(category => category.Code == FinanceExpenseCategoryCodes.Storage).Id;

            PnlExpenseImportResult first = await store.ImportEntriesAsync(
                new[] { ImportedEntry(channelId, categoryId, "rrd-1", "1:2026-11-09", 100m) },
                cancellationToken);

            first.Appended.Should().Be(1);
        }

        await using (FinanceDbContext updateContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            PnlExpenseStore store = new PnlExpenseStore(updateContext, TimeProvider.System);
            PnlExpenseEntry corrected = ImportedEntry(channelId, categoryId, "rrd-1", "1:2026-11-09", 100m);
            corrected.DocumentDate = new DateOnly(2026, 11, 8);
            corrected.PeriodFrom = new DateOnly(2026, 11, 8);
            corrected.PeriodTo = new DateOnly(2026, 11, 8);
            corrected.UnitNumber = "49136715";

            PnlExpenseImportResult second = await store.ImportEntriesAsync(
                new[] { corrected },
                cancellationToken);

            second.Appended.Should().Be(0);
            second.Superseded.Should().Be(0);
            second.Updated.Should().Be(1);
            second.Duplicates.Should().Be(0);
        }

        await using (FinanceDbContext verifyContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            List<PnlExpenseEntry> rows = await verifyContext.PnlExpenseEntries
                .Where(entry => entry.ExternalEntryId == "rrd-1")
                .ToListAsync(cancellationToken);

            rows.Should().ContainSingle();
            PnlExpenseEntry current = rows[0];
            current.PeriodFrom.Should().Be(new DateOnly(2026, 11, 8));
            current.PeriodTo.Should().Be(new DateOnly(2026, 11, 8));
            current.DocumentDate.Should().Be(new DateOnly(2026, 11, 8));
            current.UnitNumber.Should().Be("49136715");
            current.SupersededByEntryId.Should().BeNull();
            current.UpdatedAt.Should().NotBeNull();
        }
    }

    [Fact]
    public async Task ImportEntries_SameExternalEntryIdAcrossCategories_SupersedesOnlyMatchingCategory()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();
        Guid channelId = Guid.NewGuid();
        Guid storageId;
        Guid advertisingId;

        await using (FinanceDbContext seedContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            PnlExpenseStore store = new PnlExpenseStore(seedContext, TimeProvider.System);
            IReadOnlyList<PnlExpenseCategory> categories = await store.GetCategoriesAsync(true, cancellationToken);
            storageId = categories.Single(category => category.Code == FinanceExpenseCategoryCodes.Storage).Id;
            advertisingId = categories.Single(category => category.Code == FinanceExpenseCategoryCodes.Advertising).Id;

            PnlExpenseImportResult first = await store.ImportEntriesAsync(
                new[]
                {
                    ImportedEntry(channelId, storageId, "rrd-shared", "1:2026-11-09", 100m),
                    ImportedEntry(channelId, advertisingId, "rrd-shared", "1:2026-11-09", 200m),
                },
                cancellationToken);

            first.Appended.Should().Be(2);
        }

        await using (FinanceDbContext updateContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            PnlExpenseStore store = new PnlExpenseStore(updateContext, TimeProvider.System);
            PnlExpenseImportResult second = await store.ImportEntriesAsync(
                new[]
                {
                    ImportedEntry(channelId, storageId, "rrd-shared", "1:2026-11-16", 150m),
                },
                cancellationToken);

            second.Appended.Should().Be(1);
            second.Superseded.Should().Be(1);
            second.Updated.Should().Be(0);
            second.Duplicates.Should().Be(0);
        }

        await using (FinanceDbContext verifyContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            List<PnlExpenseEntry> rows = await verifyContext.PnlExpenseEntries
                .Where(entry => entry.ExternalEntryId == "rrd-shared")
                .ToListAsync(cancellationToken);

            rows.Should().HaveCount(3);

            List<PnlExpenseEntry> storageRows = rows
                .Where(entry => entry.CategoryId == storageId)
                .ToList();
            storageRows.Should().HaveCount(2);
            PnlExpenseEntry supersededStorage = storageRows.Single(entry => entry.Amount == 100m);
            PnlExpenseEntry currentStorage = storageRows.Single(entry => entry.Amount == 150m);
            supersededStorage.SupersededByEntryId.Should().Be(currentStorage.Id);
            currentStorage.SupersededByEntryId.Should().BeNull();

            PnlExpenseEntry advertisingRow = rows.Should().ContainSingle(entry => entry.CategoryId == advertisingId).Subject;
            advertisingRow.Amount.Should().Be(200m);
            advertisingRow.SupersededByEntryId.Should().BeNull();
        }
    }

    [Fact]
    public async Task UniqueCurrentImportIdentityIndex_RejectsSecondCurrentRow()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();
        Guid channelId = Guid.NewGuid();
        Guid categoryId;

        await using (FinanceDbContext seedContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            PnlExpenseStore store = new PnlExpenseStore(seedContext, TimeProvider.System);
            categoryId = (await store.GetCategoriesAsync(true, cancellationToken))
                .Single(category => category.Code == FinanceExpenseCategoryCodes.Storage).Id;
            seedContext.PnlExpenseEntries.Add(ImportedEntry(channelId, categoryId, "rrd-1", "1:2026-11-09", 100m));
            await seedContext.SaveChangesAsync(cancellationToken);
        }

        await using (FinanceDbContext duplicateContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            duplicateContext.PnlExpenseEntries.Add(
                ImportedEntry(channelId, categoryId, "rrd-1", "1:2026-11-16", 150m));

            Func<Task> act = () => duplicateContext.SaveChangesAsync(cancellationToken);

            (await act.Should().ThrowAsync<DbUpdateException>())
                .Which.InnerException.Should().BeOfType<PostgresException>()
                .Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
        }
    }

    [Fact]
    public async Task SumCurrentByCategoryAsync_ProratesByDaysAndIgnoresSuperseded()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();
        Guid channelId = Guid.NewGuid();
        Guid categoryId;
        Guid currentId = Guid.NewGuid();

        await using (FinanceDbContext context = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            PnlExpenseCategory category = Category("storage", "Хранение");
            categoryId = category.Id;
            context.PnlExpenseCategories.Add(category);

            PnlExpenseEntry current = Entry(categoryId, channelId, 310m, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31));
            current.Id = currentId;
            context.PnlExpenseEntries.Add(current);

            PnlExpenseEntry old = Entry(categoryId, channelId, 1000m, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31));
            old.SupersededByEntryId = currentId;
            old.SupersededAt = DateTimeOffset.UtcNow;
            context.PnlExpenseEntries.Add(old);

            PnlExpenseEntry tenantLevel = Entry(categoryId, channelId: null, 500m, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31));
            context.PnlExpenseEntries.Add(tenantLevel);

            await context.SaveChangesAsync(cancellationToken);
        }

        await using (FinanceDbContext queryContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            PnlExpenseStore store = new PnlExpenseStore(queryContext, TimeProvider.System);

            IReadOnlyList<PnlExpenseCategoryAmount> channelAmounts = await store.SumCurrentByCategoryAsync(
                new DateOnly(2026, 8, 1),
                new DateOnly(2026, 8, 10),
                channelId: channelId,
                categoryId: null,
                currency: "RUB",
                cancellationToken);

            channelAmounts.Should().ContainSingle();
            channelAmounts[0].CategoryId.Should().Be(categoryId);
            channelAmounts[0].Amount.Should().BeApproximately(100m, 0.0001m);

            IReadOnlyList<PnlExpenseCategoryAmount> allAmounts = await store.SumCurrentByCategoryAsync(
                new DateOnly(2026, 8, 1),
                new DateOnly(2026, 8, 10),
                channelId: null,
                categoryId: null,
                currency: "RUB",
                cancellationToken);

            allAmounts.Should().ContainSingle();
            allAmounts[0].CategoryId.Should().Be(categoryId);
            allAmounts[0].Amount.Should().BeApproximately(261.290322580645m, 0.0001m);
        }
    }

    [Fact]
    public async Task SumCurrentByCategoryAsync_GroupsCategoriesWithDirectionsAndFullAndPartialOverlap()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();
        Guid channelId = Guid.NewGuid();
        Guid storageId;
        Guid advertisingId;

        await using (FinanceDbContext context = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            PnlExpenseCategory storage = Category("storage", "Хранение");
            PnlExpenseCategory advertising = Category("advertising", "Реклама");
            storageId = storage.Id;
            advertisingId = advertising.Id;
            context.PnlExpenseCategories.AddRange(storage, advertising);

            PnlExpenseEntry partialExpense = Entry(
                storageId,
                channelId,
                310m,
                new DateOnly(2026, 8, 1),
                new DateOnly(2026, 8, 31));
            PnlExpenseEntry income = Entry(
                storageId,
                channelId,
                50m,
                new DateOnly(2026, 8, 1),
                new DateOnly(2026, 8, 10));
            income.Direction = PnlEntryDirection.Income;

            PnlExpenseEntry fullExpense = Entry(
                advertisingId,
                channelId,
                200m,
                new DateOnly(2026, 8, 1),
                new DateOnly(2026, 8, 5));

            PnlExpenseEntry outside = Entry(
                advertisingId,
                channelId,
                999m,
                new DateOnly(2026, 7, 1),
                new DateOnly(2026, 7, 31));

            PnlExpenseEntry superseded = Entry(
                storageId,
                channelId,
                1000m,
                new DateOnly(2026, 8, 1),
                new DateOnly(2026, 8, 31));
            superseded.SupersededByEntryId = Guid.NewGuid();
            superseded.SupersededAt = DateTimeOffset.UtcNow;

            context.PnlExpenseEntries.AddRange(partialExpense, income, fullExpense, outside, superseded);
            await context.SaveChangesAsync(cancellationToken);
        }

        await using (FinanceDbContext queryContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            PnlExpenseStore store = new PnlExpenseStore(queryContext, TimeProvider.System);

            IReadOnlyList<PnlExpenseCategoryAmount> augustFirstTenDays = await store.SumCurrentByCategoryAsync(
                new DateOnly(2026, 8, 1),
                new DateOnly(2026, 8, 10),
                channelId: channelId,
                categoryId: null,
                currency: "RUB",
                cancellationToken);

            augustFirstTenDays.Should().HaveCount(2);
            augustFirstTenDays.Single(amount => amount.CategoryId == storageId)
                .Amount.Should().BeApproximately(50m, 0.0001m);
            augustFirstTenDays.Single(amount => amount.CategoryId == advertisingId)
                .Amount.Should().Be(200m);

            IReadOnlyList<PnlExpenseCategoryAmount> fullAugust = await store.SumCurrentByCategoryAsync(
                new DateOnly(2026, 8, 1),
                new DateOnly(2026, 8, 31),
                channelId: channelId,
                categoryId: null,
                currency: "RUB",
                cancellationToken);

            fullAugust.Should().HaveCount(2);
            fullAugust.Single(amount => amount.CategoryId == storageId)
                .Amount.Should().Be(260m);
            fullAugust.Single(amount => amount.CategoryId == advertisingId)
                .Amount.Should().Be(200m);
        }
    }

    [Fact]
    public async Task ListEntriesAsync_PagesAndCountsCurrentRows()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();
        Guid categoryId;

        await using (FinanceDbContext context = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            PnlExpenseCategory category = Category("custom", "Прочее");
            categoryId = category.Id;
            context.PnlExpenseCategories.Add(category);

            for (int day = 1; day <= 3; day++)
            {
                context.PnlExpenseEntries.Add(
                    Entry(categoryId, channelId: null, 100m, new DateOnly(2026, 8, day), new DateOnly(2026, 8, day)));
            }

            await context.SaveChangesAsync(cancellationToken);
        }

        await using (FinanceDbContext queryContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            PnlExpenseStore store = new PnlExpenseStore(queryContext, TimeProvider.System);

            PnlExpenseEntryPage page = await store.ListEntriesAsync(
                new DateOnly(2026, 8, 1),
                new DateOnly(2026, 8, 31),
                channelId: null,
                categoryId: null,
                currency: "RUB",
                skip: 1,
                take: 2,
                cancellationToken);

            page.TotalCount.Should().Be(3);
            page.Items.Should().HaveCount(2);
            page.Items[0].PeriodFrom.Should().Be(new DateOnly(2026, 8, 2));
            page.Items[1].PeriodFrom.Should().Be(new DateOnly(2026, 8, 1));
        }
    }

    [Fact]
    public async Task ListEntriesAsync_ChannelFilter_ExcludesTenantLevelExpenses()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();
        Guid channelId = Guid.NewGuid();
        Guid categoryId;

        await using (FinanceDbContext context = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            PnlExpenseCategory category = Category("custom", "Прочее");
            categoryId = category.Id;
            context.PnlExpenseCategories.Add(category);
            context.PnlExpenseEntries.Add(
                Entry(categoryId, channelId, 100m, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31)));
            context.PnlExpenseEntries.Add(
                Entry(categoryId, channelId: null, 50m, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31)));
            await context.SaveChangesAsync(cancellationToken);
        }

        await using (FinanceDbContext queryContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            PnlExpenseStore store = new PnlExpenseStore(queryContext, TimeProvider.System);

            PnlExpenseEntryPage filtered = await store.ListEntriesAsync(
                new DateOnly(2026, 8, 1),
                new DateOnly(2026, 8, 31),
                channelId: channelId,
                categoryId: null,
                currency: "RUB",
                skip: 0,
                take: 100,
                cancellationToken);

            filtered.TotalCount.Should().Be(1);
            filtered.Items.Should().ContainSingle();
            filtered.Items[0].ChannelId.Should().Be(channelId);

            PnlExpenseEntryPage all = await store.ListEntriesAsync(
                new DateOnly(2026, 8, 1),
                new DateOnly(2026, 8, 31),
                channelId: null,
                categoryId: null,
                currency: "RUB",
                skip: 0,
                take: 100,
                cancellationToken);

            all.TotalCount.Should().Be(2);
        }
    }

    [Fact]
    public async Task CategoryNameIndex_RejectsCaseInsensitiveDuplicate()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();

        await using (FinanceDbContext seedContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            seedContext.PnlExpenseCategories.Add(Category("storage", "Хранение"));
            await seedContext.SaveChangesAsync(cancellationToken);
        }

        await using (FinanceDbContext duplicateContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            duplicateContext.PnlExpenseCategories.Add(Category("custom-1", "хранение"));

            Func<Task> act = () => duplicateContext.SaveChangesAsync(cancellationToken);

            (await act.Should().ThrowAsync<DbUpdateException>())
                .Which.InnerException.Should().BeOfType<PostgresException>()
                .Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
        }
    }

    private static PnlExpenseCategory Category(string code, string name)
    {
        return new PnlExpenseCategory
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = name,
            IsSystem = false,
            SortOrder = 10,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static PnlExpenseEntry ImportedEntry(
        Guid channelId,
        Guid categoryId,
        string externalEntryId,
        string reportInstanceKey,
        decimal amount)
    {
        return new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = categoryId,
            ChannelId = channelId,
            Amount = amount,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 11, 9),
            PeriodFrom = new DateOnly(2026, 11, 2),
            PeriodTo = new DateOnly(2026, 11, 8),
            Source = PnlExpenseSource.WbReport,
            ExternalEntryId = externalEntryId,
            ReportInstanceKey = reportInstanceKey,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static PnlExpenseEntry Entry(
        Guid categoryId,
        Guid? channelId,
        decimal amount,
        DateOnly periodFrom,
        DateOnly periodTo)
    {
        return new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = categoryId,
            ChannelId = channelId,
            Amount = amount,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = periodFrom,
            PeriodFrom = periodFrom,
            PeriodTo = periodTo,
            Source = PnlExpenseSource.Manual,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }
}
