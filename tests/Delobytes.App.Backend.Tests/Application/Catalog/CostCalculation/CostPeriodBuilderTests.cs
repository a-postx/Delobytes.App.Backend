using System;
using System.Collections.Generic;
using System.Linq;
using Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using FluentAssertions;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.CostCalculation;

public class CostPeriodBuilderTests
{
    private static readonly Guid ProductId = Guid.NewGuid();

    [Fact]
    public void Build_EmptySeries_ReturnsNoPeriods()
    {
        IReadOnlyList<CostPeriod> periods = CostPeriodBuilder.Build(Array.Empty<CostBreakdown>());

        periods.Should().BeEmpty();
    }

    [Fact]
    public void Build_SingleCalculation_ReturnsOneOpenPeriod()
    {
        IReadOnlyList<CostPeriod> periods = CostPeriodBuilder.Build(new[]
        {
            Breakdown("2026-02-01", 100m),
        });

        periods.Should().ContainSingle();
        periods[0].ValidFrom.Should().Be(new DateOnly(2026, 2, 1));
        periods[0].ValidTo.Should().BeNull();
        periods[0].TotalCost.Should().Be(100m);
    }

    [Fact]
    public void Build_IdenticalNeighbouringCosts_MergeIntoOnePeriod()
    {
        IReadOnlyList<CostPeriod> periods = CostPeriodBuilder.Build(new[]
        {
            Breakdown("2026-02-01", 100m),
            Breakdown("2026-03-01", 100m),
            Breakdown("2026-04-01", 100m),
        });

        periods.Should().ContainSingle();
        periods[0].ValidFrom.Should().Be(new DateOnly(2026, 2, 1));
        periods[0].ValidTo.Should().BeNull();
    }

    [Fact]
    public void Build_TotalChange_ClosesPreviousPeriodOnTheChangeDate()
    {
        IReadOnlyList<CostPeriod> periods = CostPeriodBuilder.Build(new[]
        {
            Breakdown("2026-02-01", 219m),
            Breakdown("2026-05-14", 229m),
        });

        periods.Should().HaveCount(2);
        periods[0].ValidFrom.Should().Be(new DateOnly(2026, 2, 1));
        periods[0].ValidTo.Should().Be(new DateOnly(2026, 5, 14));
        periods[0].TotalCost.Should().Be(219m);
        periods[1].ValidFrom.Should().Be(new DateOnly(2026, 5, 14));
        periods[1].ValidTo.Should().BeNull();
        periods[1].TotalCost.Should().Be(229m);
    }

    [Fact]
    public void Build_BasisChangeWithSameTotal_StartsNewPeriod()
    {
        IReadOnlyList<CostPeriod> periods = CostPeriodBuilder.Build(new[]
        {
            Breakdown("2026-02-01", 229m),
            Breakdown("2026-05-14", 229m, basis: CostBasis.DirectCost),
        });

        periods.Should().HaveCount(2);
        periods[1].Basis.Should().Be(CostBasis.DirectCost);
    }

    [Fact]
    public void Build_CompletenessChangeWithSameTotal_StartsNewPeriod()
    {
        IReadOnlyList<CostPeriod> periods = CostPeriodBuilder.Build(new[]
        {
            Breakdown("2026-02-01", 229m, complete: false),
            Breakdown("2026-05-14", 229m),
        });

        periods.Should().HaveCount(2);
        periods[0].IsComplete.Should().BeFalse();
        periods[1].IsComplete.Should().BeTrue();
    }

    [Fact]
    public void Build_OnlyNeighbouringDatesMerge_LaterReturnToTheSameTotalIsNotCollapsed()
    {
        IReadOnlyList<CostPeriod> periods = CostPeriodBuilder.Build(new[]
        {
            Breakdown("2026-02-01", 219m),
            Breakdown("2026-03-01", 229m),
            Breakdown("2026-04-01", 219m),
        });

        periods.Select(period => period.TotalCost).Should().Equal(219m, 229m, 219m);
        periods[^1].ValidTo.Should().BeNull();
    }

    private static CostBreakdown Breakdown(
        string date,
        decimal total,
        CostBasis basis = CostBasis.Components,
        bool complete = true)
    {
        IReadOnlyList<CostWarning> warnings = complete
            ? Array.Empty<CostWarning>()
            : new[] { new CostWarning(CostWarningType.MissingBom, "Состав не задан", null) };

        return new CostBreakdown(
            ProductId,
            DateOnly.Parse(date),
            MaterialCost: total,
            LogisticsCost: 0m,
            PackagingCost: 0m,
            LaborCost: 0m,
            TotalCost: total,
            Lines: Array.Empty<CostLine>(),
            Warnings: warnings,
            Basis: basis,
            DirectCost: basis == CostBasis.DirectCost ? total : 0m);
    }
}
