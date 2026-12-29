using Delobytes.App.Backend.Finance.Application.Expenses;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using FluentAssertions;

namespace Delobytes.App.Backend.Tests.Application.Finance;

/// <summary>
/// Periodic expenses: an entry reports its share of the reporting range, never more than its amount,
/// and the category breakdown always adds up to the total.
/// </summary>
public class PnlExpenseCalculatorTests
{
    [Fact]
    public void EffectiveCost_FullOverlap_ReturnsTheWholeAmount()
    {
        PnlExpenseEntry entry = Entry(1000m, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31));

        PnlExpenseCalculator.EffectiveCost(entry, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31))
            .Should().Be(1000m);
    }

    [Fact]
    public void EffectiveCost_PartialOverlap_ProratesByDays()
    {
        PnlExpenseEntry entry = Entry(1000m, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31));

        // 15 of 31 days.
        PnlExpenseCalculator.EffectiveCost(entry, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 15))
            .Should().Be(483.87m);
    }

    [Fact]
    public void EffectiveCost_OutsideTheRange_ReturnsZero()
    {
        PnlExpenseEntry entry = Entry(1000m, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31));

        PnlExpenseCalculator.EffectiveCost(entry, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30))
            .Should().Be(0m);
    }

    [Fact]
    public void Sum_RoundsOncePerCategoryInsteadOfPerEntry()
    {
        Guid storageId = Guid.NewGuid();
        Dictionary<Guid, PnlExpenseCategory> categories = new()
        {
            [storageId] = new PnlExpenseCategory
            {
                Id = storageId,
                Code = "storage",
                Name = "Хранение",
            },
        };

        List<PnlExpenseEntry> entries = new()
        {
            Entry(0.005m, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31), storageId),
            Entry(0.005m, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31), storageId),
            Entry(0.005m, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31), storageId),
        };

        PnlExpensePeriodTotal total = PnlExpenseCalculator.Sum(
            entries,
            categories,
            new DateOnly(2026, 8, 1),
            new DateOnly(2026, 8, 31));

        // Rounding each entry would give 0.01 * 3 = 0.03; the exact sum 0.015 rounds to 0.02.
        total.Amount.Should().Be(0.02m);
        total.Categories.Should().ContainSingle().Which.Amount.Should().Be(0.02m);
    }

    [Fact]
    public void Sum_GroupsByCategoryAndAddsUpToTheTotal()
    {
        Guid storageId = Guid.NewGuid();
        Guid rentId = Guid.NewGuid();

        Dictionary<Guid, PnlExpenseCategory> categories = new()
        {
            [storageId] = new PnlExpenseCategory
            {
                Id = storageId,
                Code = "storage",
                Name = "Хранение",
            },
            [rentId] = new PnlExpenseCategory
            {
                Id = rentId,
                Code = "return_fees",
                Name = "Обработка возвратов",
            },
        };

        List<PnlExpenseEntry> entries = new()
        {
            Entry(1000m, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31), storageId),
            Entry(500m, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31), storageId),
            Entry(700m, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31), rentId),
            Entry(9000m, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), rentId),
        };

        PnlExpensePeriodTotal total = PnlExpenseCalculator.Sum(
            entries,
            categories,
            new DateOnly(2026, 8, 1),
            new DateOnly(2026, 8, 31));

        total.Amount.Should().Be(2200m);
        total.Categories.Should().HaveCount(2);
        total.Categories[0].Name.Should().Be("Хранение");
        total.Categories[0].Amount.Should().Be(1500m);
        total.Categories[1].Name.Should().Be("Обработка возвратов");
        total.Categories[1].Amount.Should().Be(700m);
        total.Categories.Sum(item => item.Amount).Should().Be(total.Amount);
    }

    private static PnlExpenseEntry Entry(
        decimal amount,
        DateOnly from,
        DateOnly to,
        Guid? categoryId = null)
    {
        return new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = categoryId ?? Guid.NewGuid(),
            Amount = amount,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = from,
            PeriodFrom = from,
            PeriodTo = to,
            Source = PnlExpenseSource.Manual,
        };
    }
}
