using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Finance.Application.Commands;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Application.Queries;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using Delobytes.App.Backend.Tests.Application.Finance.Fakes;
using FluentAssertions;
using FluentValidation;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Finance;

/// <summary>
/// Manual periodic expenses and their categories: validation, tenant currency, audit fields and
/// the range share the list reports.
/// </summary>
public class PnlExpenseCommandsTests
{
    private static readonly Guid UserId = Guid.NewGuid();

    [Fact]
    public async Task CreateExpense_Valid_SavesManualEntryInTenantCurrency()
    {
        InMemoryPnlExpenseStore store = new InMemoryPnlExpenseStore();
        PnlExpenseCategory category = await AddCategoryAsync(store);

        CreatePnlExpenseCommandHandler handler = new CreatePnlExpenseCommandHandler(
            store,
            SettingsProvider().Object,
            UserContext().Object,
            TimeProvider.System);

        PnlExpenseEntryView view = await handler.Handle(
            new CreatePnlExpenseCommand
            {
                CategoryId = category.Id,
                Amount = 1234.567m,
                PeriodFrom = new DateOnly(2026, 8, 1),
                PeriodTo = new DateOnly(2026, 8, 31),
                Description = "  Хранение за август  ",
            },
            CancellationToken.None);

        store.Entries.Should().ContainSingle();
        PnlExpenseEntry entry = store.Entries[0];

        entry.CategoryId.Should().Be(category.Id);
        entry.Amount.Should().Be(1234.57m);
        entry.Direction.Should().Be(PnlEntryDirection.Expense);
        entry.Currency.Should().Be("RUB");
        entry.Source.Should().Be(PnlExpenseSource.Manual);
        entry.DocumentDate.Should().Be(new DateOnly(2026, 8, 1));
        entry.Description.Should().Be("Хранение за август");
        entry.CreatedByUserId.Should().Be(UserId);
        entry.CreatedAt.Should().NotBe(default);

        view.CategoryName.Should().Be(category.Name);
        view.AmountInRange.Should().Be(1234.57m);
    }

    [Fact]
    public async Task CreateExpense_NonPositiveAmount_ThrowsValidationException()
    {
        InMemoryPnlExpenseStore store = new InMemoryPnlExpenseStore();
        PnlExpenseCategory category = await AddCategoryAsync(store);

        CreatePnlExpenseCommandHandler handler = new CreatePnlExpenseCommandHandler(
            store,
            SettingsProvider().Object,
            UserContext().Object,
            TimeProvider.System);

        Func<Task> act = () => handler.Handle(
            new CreatePnlExpenseCommand
            {
                CategoryId = category.Id,
                Amount = 0m,
                PeriodFrom = new DateOnly(2026, 8, 1),
                PeriodTo = new DateOnly(2026, 8, 31),
            },
            CancellationToken.None);

        await act.Should().ThrowAsync<ValidationException>();
        store.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateExpense_UnknownCategory_ThrowsValidationException()
    {
        InMemoryPnlExpenseStore store = new InMemoryPnlExpenseStore();

        CreatePnlExpenseCommandHandler handler = new CreatePnlExpenseCommandHandler(
            store,
            SettingsProvider().Object,
            UserContext().Object,
            TimeProvider.System);

        Func<Task> act = () => handler.Handle(
            new CreatePnlExpenseCommand
            {
                CategoryId = Guid.NewGuid(),
                Amount = 100m,
                PeriodFrom = new DateOnly(2026, 8, 1),
                PeriodTo = new DateOnly(2026, 8, 31),
            },
            CancellationToken.None);

        await act.Should().ThrowAsync<ValidationException>();
    }

    [Fact]
    public async Task UpdateExpense_NotFound_ReturnsNotFound()
    {
        InMemoryPnlExpenseStore store = new InMemoryPnlExpenseStore();

        UpdatePnlExpenseCommandHandler handler = new UpdatePnlExpenseCommandHandler(
            store,
            UserContext().Object,
            TimeProvider.System);

        PnlExpenseMutationResult result = await handler.Handle(
            new UpdatePnlExpenseCommand
            {
                Id = Guid.NewGuid(),
                CategoryId = Guid.NewGuid(),
                Amount = 100m,
                PeriodFrom = new DateOnly(2026, 8, 1),
                PeriodTo = new DateOnly(2026, 8, 31),
            },
            CancellationToken.None);

        result.NotFound.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateAndDeleteExpense_ApplyToExistingEntry()
    {
        InMemoryPnlExpenseStore store = new InMemoryPnlExpenseStore();
        PnlExpenseCategory category = await AddCategoryAsync(store);
        Guid channelId = Guid.NewGuid();

        PnlExpenseEntry existing = new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = category.Id,
            Amount = 100m,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 8, 1),
            PeriodFrom = new DateOnly(2026, 8, 1),
            PeriodTo = new DateOnly(2026, 8, 31),
            Source = PnlExpenseSource.Manual,
        };

        store.Entries.Add(existing);

        UpdatePnlExpenseCommandHandler updateHandler = new UpdatePnlExpenseCommandHandler(
            store,
            UserContext().Object,
            TimeProvider.System);

        PnlExpenseMutationResult updated = await updateHandler.Handle(
            new UpdatePnlExpenseCommand
            {
                Id = existing.Id,
                CategoryId = category.Id,
                ChannelId = channelId,
                Amount = 250.5m,
                PeriodFrom = new DateOnly(2026, 9, 1),
                PeriodTo = new DateOnly(2026, 9, 30),
                Description = "Комментарий к расходу",
            },
            CancellationToken.None);

        updated.NotFound.Should().BeFalse();
        updated.Entry.Should().NotBeNull();
        existing.Amount.Should().Be(250.5m);
        existing.ChannelId.Should().Be(channelId);
        existing.PeriodFrom.Should().Be(new DateOnly(2026, 9, 1));
        existing.Description.Should().Be("Комментарий к расходу");
        existing.UpdatedByUserId.Should().Be(UserId);
        existing.UpdatedAt.Should().NotBeNull();

        DeletePnlExpenseCommandHandler deleteHandler = new DeletePnlExpenseCommandHandler(store);
        PnlExpenseMutationResult deleted = await deleteHandler.Handle(
            new DeletePnlExpenseCommand { Id = existing.Id },
            CancellationToken.None);

        deleted.NotFound.Should().BeFalse();
        store.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateAndDeleteExpense_ImportedEntry_ThrowsValidationException()
    {
        InMemoryPnlExpenseStore store = new InMemoryPnlExpenseStore();
        PnlExpenseCategory category = await AddCategoryAsync(store);
        PnlExpenseEntry imported = new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = category.Id,
            ChannelId = Guid.NewGuid(),
            Amount = 100m,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 8, 1),
            PeriodFrom = new DateOnly(2026, 8, 1),
            PeriodTo = new DateOnly(2026, 8, 31),
            Source = PnlExpenseSource.WbReport,
            ExternalEntryId = "rrd-1",
            ReportInstanceKey = "1:2026-08-03",
        };

        store.Entries.Add(imported);

        UpdatePnlExpenseCommandHandler updateHandler = new UpdatePnlExpenseCommandHandler(
            store,
            UserContext().Object,
            TimeProvider.System);

        Func<Task> update = () => updateHandler.Handle(
            new UpdatePnlExpenseCommand
            {
                Id = imported.Id,
                CategoryId = category.Id,
                Amount = 250.5m,
                PeriodFrom = new DateOnly(2026, 9, 1),
                PeriodTo = new DateOnly(2026, 9, 30),
            },
            CancellationToken.None);

        await update.Should().ThrowAsync<ValidationException>();

        DeletePnlExpenseCommandHandler deleteHandler = new DeletePnlExpenseCommandHandler(store);
        Func<Task> delete = () => deleteHandler.Handle(
            new DeletePnlExpenseCommand { Id = imported.Id },
            CancellationToken.None);

        await delete.Should().ThrowAsync<ValidationException>();
        store.Entries.Should().ContainSingle();
        imported.Amount.Should().Be(100m);
    }

    [Fact]
    public async Task GetExpenses_ReportsTheShareInsideTheRequestedRange()
    {
        InMemoryPnlExpenseStore store = new InMemoryPnlExpenseStore();
        PnlExpenseCategory category = await AddCategoryAsync(store);

        store.Entries.Add(new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = category.Id,
            Amount = 310m,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 8, 1),
            PeriodFrom = new DateOnly(2026, 8, 1),
            PeriodTo = new DateOnly(2026, 8, 31),
            Source = PnlExpenseSource.Manual,
            UnitNumber = "49136715",
        });

        GetPnlExpensesQueryHandler handler = new GetPnlExpensesQueryHandler(
            store,
            SettingsProvider().Object);

        PnlExpenseListResponse response = await handler.Handle(
            new GetPnlExpensesQuery
            {
                From = new DateOnly(2026, 8, 1),
                To = new DateOnly(2026, 8, 10),
            },
            CancellationToken.None);

        response.Items.Should().ContainSingle();
        response.Items[0].UnitNumber.Should().Be("49136715");
        response.Items[0].Amount.Should().Be(310m);
        response.Items[0].AmountInRange.Should().Be(100m);
        response.TotalAmount.Should().Be(100m);
        response.TotalCount.Should().Be(1);
        response.Page.Should().Be(1);
        response.PageSize.Should().Be(GetPnlExpensesQuery.DefaultPageSize);
        response.Currency.Should().Be("RUB");
    }

    [Fact]
    public async Task GetExpenses_PagesItemsAndReportsTheFullRangeTotal()
    {
        InMemoryPnlExpenseStore store = new InMemoryPnlExpenseStore();
        PnlExpenseCategory category = await AddCategoryAsync(store);

        for (int day = 1; day <= 3; day++)
        {
            store.Entries.Add(new PnlExpenseEntry
            {
                Id = Guid.NewGuid(),
                CategoryId = category.Id,
                Amount = 100m,
                Direction = PnlEntryDirection.Expense,
                Currency = "RUB",
                DocumentDate = new DateOnly(2026, 8, day),
                PeriodFrom = new DateOnly(2026, 8, day),
                PeriodTo = new DateOnly(2026, 8, day),
                Source = PnlExpenseSource.Manual,
                CreatedAt = new DateTimeOffset(2026, 8, day, 0, 0, 0, TimeSpan.Zero),
            });
        }

        GetPnlExpensesQueryHandler handler = new GetPnlExpensesQueryHandler(
            store,
            SettingsProvider().Object);

        PnlExpenseListResponse response = await handler.Handle(
            new GetPnlExpensesQuery
            {
                From = new DateOnly(2026, 8, 1),
                To = new DateOnly(2026, 8, 31),
                Page = 1,
                PageSize = 2,
            },
            CancellationToken.None);

        response.Items.Should().HaveCount(2);
        response.TotalCount.Should().Be(3);
        response.Page.Should().Be(1);
        response.PageSize.Should().Be(2);
        response.TotalAmount.Should().Be(300m);
    }

    [Fact]
    public async Task GetExpenses_ChannelFilter_ExcludesTenantLevelExpenses()
    {
        InMemoryPnlExpenseStore store = new InMemoryPnlExpenseStore();
        PnlExpenseCategory category = await AddCategoryAsync(store);
        Guid channelOne = Guid.NewGuid();
        Guid channelTwo = Guid.NewGuid();

        store.Entries.Add(new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = category.Id,
            ChannelId = null,
            Amount = 50m,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 8, 1),
            PeriodFrom = new DateOnly(2026, 8, 1),
            PeriodTo = new DateOnly(2026, 8, 31),
            Source = PnlExpenseSource.Manual,
        });

        store.Entries.Add(new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = category.Id,
            ChannelId = channelOne,
            Amount = 100m,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 8, 1),
            PeriodFrom = new DateOnly(2026, 8, 1),
            PeriodTo = new DateOnly(2026, 8, 31),
            Source = PnlExpenseSource.Manual,
        });

        store.Entries.Add(new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = category.Id,
            ChannelId = channelTwo,
            Amount = 200m,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 8, 1),
            PeriodFrom = new DateOnly(2026, 8, 1),
            PeriodTo = new DateOnly(2026, 8, 31),
            Source = PnlExpenseSource.Manual,
        });

        GetPnlExpensesQueryHandler handler = new GetPnlExpensesQueryHandler(
            store,
            SettingsProvider().Object);

        PnlExpenseListResponse filtered = await handler.Handle(
            new GetPnlExpensesQuery
            {
                From = new DateOnly(2026, 8, 1),
                To = new DateOnly(2026, 8, 31),
                ChannelId = channelOne,
            },
            CancellationToken.None);

        filtered.Items.Should().ContainSingle();
        filtered.Items[0].ChannelId.Should().Be(channelOne);
        filtered.TotalCount.Should().Be(1);
        filtered.TotalAmount.Should().Be(100m);

        PnlExpenseListResponse all = await handler.Handle(
            new GetPnlExpensesQuery
            {
                From = new DateOnly(2026, 8, 1),
                To = new DateOnly(2026, 8, 31),
            },
            CancellationToken.None);

        all.Items.Should().HaveCount(3);
        all.TotalCount.Should().Be(3);
        all.TotalAmount.Should().Be(350m);
    }

    [Fact]
    public async Task GetCategories_SeedsSystemCategories()
    {
        InMemoryPnlExpenseStore store = new InMemoryPnlExpenseStore();
        GetPnlExpenseCategoriesQueryHandler handler = new GetPnlExpenseCategoriesQueryHandler(store);

        PnlExpenseCategoryListResponse response = await handler.Handle(new GetPnlExpenseCategoriesQuery(), CancellationToken.None);

        store.DefaultsSeeded.Should().BeTrue();
        response.Items.Should().HaveCount(2);
        response.Items.Should().OnlyContain(category => category.IsSystem);
        response.Items.Select(category => category.Code).Should().Equal(
            FinanceExpenseCategoryCodes.Storage,
            FinanceExpenseCategoryCodes.Advertising);
        response.Items[0].Name.Should().Be("Хранение");
        response.Items[1].Name.Should().Be("Реклама");
        response.Items[1].SortOrder.Should().Be(20);
    }

    [Fact]
    public async Task CreateCategory_AddsCustomCategory()
    {
        InMemoryPnlExpenseStore store = new InMemoryPnlExpenseStore();
        CreatePnlExpenseCategoryCommandHandler handler = new CreatePnlExpenseCategoryCommandHandler(
            store,
            TimeProvider.System);

        PnlExpenseCategoryView view = await handler.Handle(
            new CreatePnlExpenseCategoryCommand
            {
                Name = "  Упаковка  ",
            },
            CancellationToken.None);

        view.Name.Should().Be("Упаковка");
        view.IsSystem.Should().BeFalse();
        view.Code.Should().StartWith("custom-");
        store.Categories.Should().Contain(category => category.Id == view.Id);
        store.Categories.Single(category => category.Id == view.Id).Name.Should().Be("Упаковка");
    }

    [Fact]
    public async Task CreateCategory_CaseInsensitiveDuplicate_ThrowsValidationException()
    {
        InMemoryPnlExpenseStore store = new InMemoryPnlExpenseStore();
        CreatePnlExpenseCategoryCommandHandler handler = new CreatePnlExpenseCategoryCommandHandler(
            store,
            TimeProvider.System);

        Func<Task> act = () => handler.Handle(
            new CreatePnlExpenseCategoryCommand
            {
                Name = "хранение",
            },
            CancellationToken.None);

        await act.Should().ThrowAsync<ValidationException>();
    }

    private static async Task<PnlExpenseCategory> AddCategoryAsync(InMemoryPnlExpenseStore store)
    {
        PnlExpenseCategory category = new PnlExpenseCategory
        {
            Id = Guid.NewGuid(),
            Code = "storage",
            Name = "Хранение",
            IsSystem = true,
            SortOrder = 10,
        };

        await store.AddCategoryAsync(category, CancellationToken.None);
        return category;
    }

    private static Mock<ITenantSettingsProvider> SettingsProvider()
    {
        Mock<ITenantSettingsProvider> provider = new Mock<ITenantSettingsProvider>();

        provider
            .Setup(p => p.GetAccountingSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantAccountingSettings { Currency = "RUB", TimeZoneId = "UTC" });

        return provider;
    }

    private static Mock<IUserContext> UserContext()
    {
        Mock<IUserContext> context = new Mock<IUserContext>();
        context.SetupGet(c => c.UserId).Returns(UserId);
        return context;
    }
}
