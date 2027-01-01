using Delobytes.App.Backend.Finance.Application.Queries;
using Delobytes.App.Backend.Finance.Application.ReadModels;
using Delobytes.App.Backend.Finance.Domain.Enums;

namespace Delobytes.App.Backend.Finance.Application.Aggregation;

/// <summary>
/// Folds line views into the totals of one summary group. Every figure is accumulated where it
/// belongs, so no intermediate list per column is allocated and the coverage parts stay disjoint
/// by construction.
/// </summary>
public sealed class PnlSummaryGroup
{
    private decimal? _revenue;
    private decimal? _commission;
    private decimal? _acquiring;
    private decimal? _deliveryFee;
    private decimal? _refund;
    private decimal? _compensation;
    private decimal? _penalty;
    private decimal? _netRevenue;
    private decimal? _productionCost;
    private decimal? _estimatedTax;
    private decimal? _margin;
    private decimal? _marginFromSales;
    private decimal? _marginWithoutSale;
    private decimal? _taxAdjustedMargin;
    private decimal? _controlDifference;
    private decimal _revenueWithMargin;
    private decimal _productionCostWithMargin;
    private decimal _revenueWithoutCost;
    private decimal _netRevenueWithMargin;
    private decimal _netRevenueWithoutCost;
    private decimal _taxAdjustedRevenue;
    private decimal _taxAdjustedNetRevenue;
    private decimal _provisionalRevenue;
    private decimal _overdueRevenue;
    private decimal _closedWithExceptionRevenue;
    private int _lines;
    private int _linesWithMargin;
    private int _overdueLines;
    private int _linesWithTaxAdjustedMargin;
    private int _quantityOrdered;
    private int _quantitySold;
    private PnlLineCompleteness _worst = PnlLineCompleteness.Complete;

    /// <param name="groupId">Identifier of the grouping dimension, or null for a dimensionless or unlinked group.</param>
    /// <param name="periodStart">Start of the period bucket the group belongs to.</param>
    public PnlSummaryGroup(Guid? groupId, DateOnly periodStart)
    {
        GroupId = groupId;
        PeriodStart = periodStart;
    }

    /// <summary>Gets the identifier of the grouping dimension, or null when the group carries none.</summary>
    public Guid? GroupId { get; }

    /// <summary>Gets the start of the period bucket the group was folded into.</summary>
    public DateOnly PeriodStart { get; }

    /// <summary>
    /// Gets a value indicating whether the group is a synthetic zero row of a contiguity fill. Such
    /// a row is never merged into a total: it carries no lines and exists only so a chart has no holes.
    /// </summary>
    public bool IsEmptyPeriod { get; private set; }

    /// <summary>
    /// Gets the earliest period date folded into the group. A total-period group is keyed by a
    /// sentinel, so this is what the reported period start falls back to.
    /// </summary>
    public DateOnly? EarliestPeriodDate { get; private set; }

    /// <summary>
    /// Gets the latest period date folded into the group. A total-period group reports it as the
    /// period end when the filter has no upper bound.
    /// </summary>
    public DateOnly? LatestPeriodDate { get; private set; }

    // A period without lines: the money it would have carried is zero, not unknown, so the
    // fields accumulate from zero. The margin stays null, as no line has a cost to derive it.
    public static PnlSummaryGroup EmptyPeriod(Guid? groupId, DateOnly periodStart)
    {
        return new PnlSummaryGroup(groupId, periodStart)
        {
            IsEmptyPeriod = true,
            _revenue = 0m,
            _commission = 0m,
            _acquiring = 0m,
            _deliveryFee = 0m,
            _refund = 0m,
            _compensation = 0m,
            _penalty = 0m,
            _netRevenue = 0m,
            _productionCost = 0m,
            _estimatedTax = 0m,
            _controlDifference = 0m,
            _netRevenueWithMargin = 0m,
            _netRevenueWithoutCost = 0m,
        };
    }

    public void Add(PnlLineView view, decimal? controlDifference)
    {
        _lines++;

        _revenue = Accumulate(_revenue, view.RevenueAmount);

        // The deduction components are summed over every line of the group, like the revenue they
        // split it into: a component no line reported stays unknown instead of becoming zero, and
        // the identity revenue + components = net revenue holds for the group because a missing
        // component contributes nothing to either side.
        _commission = Accumulate(_commission, view.CommissionAmount);
        _acquiring = Accumulate(_acquiring, view.AcquiringAmount);
        _deliveryFee = Accumulate(_deliveryFee, view.DeliveryFeeAmount);
        _refund = Accumulate(_refund, view.RefundAmount);
        _compensation = Accumulate(_compensation, view.CompensationAmount);
        _penalty = Accumulate(_penalty, view.PenaltyAmount);

        _netRevenue = Accumulate(_netRevenue, view.NetRevenueAmount);
        _productionCost = Accumulate(_productionCost, view.ProductionCostAmount);
        _estimatedTax = Accumulate(_estimatedTax, view.EstimatedTax);
        _taxAdjustedMargin = Accumulate(_taxAdjustedMargin, view.TaxAdjustedMargin);
        _controlDifference = Accumulate(_controlDifference, controlDifference);

        // Both quantities are summed over every line of the group: the ordered units include a
        // non-buyout, the sold ones do not, and the two must describe the same population of
        // lines so a per-unit figure can be derived from either without a second scan.
        _quantityOrdered += view.QuantityOrdered;
        _quantitySold += view.QuantitySold;

        if (!EarliestPeriodDate.HasValue || view.PeriodDate < EarliestPeriodDate.Value)
        {
            EarliestPeriodDate = view.PeriodDate;
        }

        if (!LatestPeriodDate.HasValue || view.PeriodDate > LatestPeriodDate.Value)
        {
            LatestPeriodDate = view.PeriodDate;
        }

        // The margin exists only for a line with a known and complete cost, so it is summed over
        // its own population. Every figure derived from it is summed over the same population,
        // and the rest of the revenue is reported separately, so no percentage pairs a numerator
        // and a denominator that describe different lines.
        if (view.Margin.HasValue)
        {
            _linesWithMargin++;
            _margin = Accumulate(_margin, view.Margin);

            // A line that sold nothing carries no cost of goods, so its result is its net revenue.
            // Kept apart from the sales margin: a group whose only covered lines are non-buyouts would
            // otherwise report their delivery charges as a loss on the sales themselves.
            if (view.QuantitySold > 0)
            {
                _marginFromSales = Accumulate(_marginFromSales, view.Margin);
            }
            else
            {
                _marginWithoutSale = Accumulate(_marginWithoutSale, view.Margin);
            }

            _revenueWithMargin += view.RevenueAmount ?? 0m;
            _productionCostWithMargin += view.ProductionCostAmount ?? 0m;
            _netRevenueWithMargin += view.NetRevenueAmount ?? 0m;
        }
        else
        {
            _revenueWithoutCost += view.RevenueAmount ?? 0m;
            _netRevenueWithoutCost += view.NetRevenueAmount ?? 0m;
        }

        // The tax layer has its own population, narrower than the margin one: a line needs both a
        // known margin and a resolved profile. Every tax-adjusted figure is accumulated here, so
        // its percentage pairs the same lines as its own denominator.
        if (view.TaxAdjustedMargin.HasValue)
        {
            _linesWithTaxAdjustedMargin++;
            _taxAdjustedRevenue += view.RevenueAmount ?? 0m;
            _taxAdjustedNetRevenue += view.NetRevenueAmount ?? 0m;
        }

        // The provisional part is the same population the line view flags, so the badge and the
        // filter scopes cannot describe different lines.
        if (PnlLineCompletenessSemantics.IsProvisional(view.CompletenessState))
        {
            _provisionalRevenue += view.RevenueAmount ?? 0m;
        }

        if (view.CompletenessState == PnlLineCompleteness.Overdue)
        {
            _overdueLines++;
            _overdueRevenue += view.RevenueAmount ?? 0m;
        }

        if (view.CompletenessState == PnlLineCompleteness.ClosedWithException)
        {
            _closedWithExceptionRevenue += view.RevenueAmount ?? 0m;
        }

        if (Severity(view.CompletenessState) > Severity(_worst))
        {
            _worst = view.CompletenessState;
        }
    }

    /// <summary>
    /// Loads the group from the aggregate PostgreSQL computed over the same lines and filters. The
    /// sums carry the null of an unknown money value, so the state is the one the line fold would
    /// have produced.
    /// </summary>
    public void ApplyAggregate(PnlSummaryGroupAggregate aggregate)
    {
        ArgumentNullException.ThrowIfNull(aggregate);

        _lines = aggregate.Lines;
        _revenue = aggregate.RevenueAmount;
        _commission = aggregate.CommissionAmount;
        _acquiring = aggregate.AcquiringAmount;
        _deliveryFee = aggregate.DeliveryFeeAmount;
        _refund = aggregate.RefundAmount;
        _compensation = aggregate.CompensationAmount;
        _penalty = aggregate.PenaltyAmount;
        _netRevenue = aggregate.NetRevenueAmount;
        _productionCost = aggregate.ProductionCostAmount;
        _estimatedTax = aggregate.EstimatedTax;
        _margin = aggregate.Margin;
        _marginFromSales = aggregate.MarginFromSalesAmount;
        _marginWithoutSale = aggregate.MarginWithoutSaleAmount;
        _taxAdjustedMargin = aggregate.TaxAdjustedMargin;
        _controlDifference = aggregate.ControlDifferenceAmount;
        _revenueWithMargin = aggregate.RevenueWithMarginAmount;
        _productionCostWithMargin = aggregate.ProductionCostWithMarginAmount;
        _revenueWithoutCost = aggregate.RevenueWithoutCostAmount;
        _netRevenueWithMargin = aggregate.NetRevenueWithMarginAmount;
        _netRevenueWithoutCost = aggregate.NetRevenueWithoutCostAmount;
        _taxAdjustedRevenue = aggregate.RevenueWithTaxAdjustedMarginAmount;
        _taxAdjustedNetRevenue = aggregate.NetRevenueWithTaxAdjustedMarginAmount;
        _provisionalRevenue = aggregate.ProvisionalRevenueAmount;
        _overdueRevenue = aggregate.OverdueRevenueAmount;
        _closedWithExceptionRevenue = aggregate.ClosedWithExceptionRevenueAmount;
        _linesWithMargin = aggregate.LinesWithMargin;
        _overdueLines = aggregate.OverdueLines;
        _linesWithTaxAdjustedMargin = aggregate.LinesWithTaxAdjustedMargin;
        _quantityOrdered = aggregate.QuantityOrdered;
        _quantitySold = aggregate.QuantitySold;
        _worst = StateOfSeverity(aggregate.CompletenessSeverity);
        EarliestPeriodDate = aggregate.EarliestPeriodDate;
        LatestPeriodDate = aggregate.LatestPeriodDate;
    }

    /// <summary>
    /// Adds the accumulators of another group of the same granularity. Used to roll a period series
    /// up to its total: every sum is additive and the completeness keeps the worst state.
    /// </summary>
    public void Merge(PnlSummaryGroup other)
    {
        ArgumentNullException.ThrowIfNull(other);

        _lines += other._lines;
        _revenue = Accumulate(_revenue, other._revenue);
        _commission = Accumulate(_commission, other._commission);
        _acquiring = Accumulate(_acquiring, other._acquiring);
        _deliveryFee = Accumulate(_deliveryFee, other._deliveryFee);
        _refund = Accumulate(_refund, other._refund);
        _compensation = Accumulate(_compensation, other._compensation);
        _penalty = Accumulate(_penalty, other._penalty);
        _netRevenue = Accumulate(_netRevenue, other._netRevenue);
        _productionCost = Accumulate(_productionCost, other._productionCost);
        _estimatedTax = Accumulate(_estimatedTax, other._estimatedTax);
        _margin = Accumulate(_margin, other._margin);
        _marginFromSales = Accumulate(_marginFromSales, other._marginFromSales);
        _marginWithoutSale = Accumulate(_marginWithoutSale, other._marginWithoutSale);
        _taxAdjustedMargin = Accumulate(_taxAdjustedMargin, other._taxAdjustedMargin);
        _controlDifference = Accumulate(_controlDifference, other._controlDifference);
        _revenueWithMargin += other._revenueWithMargin;
        _productionCostWithMargin += other._productionCostWithMargin;
        _revenueWithoutCost += other._revenueWithoutCost;
        _netRevenueWithMargin += other._netRevenueWithMargin;
        _netRevenueWithoutCost += other._netRevenueWithoutCost;
        _taxAdjustedRevenue += other._taxAdjustedRevenue;
        _taxAdjustedNetRevenue += other._taxAdjustedNetRevenue;
        _provisionalRevenue += other._provisionalRevenue;
        _overdueRevenue += other._overdueRevenue;
        _closedWithExceptionRevenue += other._closedWithExceptionRevenue;
        _linesWithMargin += other._linesWithMargin;
        _overdueLines += other._overdueLines;
        _linesWithTaxAdjustedMargin += other._linesWithTaxAdjustedMargin;
        _quantityOrdered += other._quantityOrdered;
        _quantitySold += other._quantitySold;

        if (Severity(other._worst) > Severity(_worst))
        {
            _worst = other._worst;
        }

        if (other.EarliestPeriodDate.HasValue
            && (!EarliestPeriodDate.HasValue || other.EarliestPeriodDate < EarliestPeriodDate))
        {
            EarliestPeriodDate = other.EarliestPeriodDate;
        }

        if (other.LatestPeriodDate.HasValue
            && (!LatestPeriodDate.HasValue || other.LatestPeriodDate > LatestPeriodDate))
        {
            LatestPeriodDate = other.LatestPeriodDate;
        }
    }

    /// <summary>
    /// Folds a product-level adjustment into the group. It carries money but is not a line, so it
    /// must not change the line count, completeness or tax coverage of the group.
    /// </summary>
    public void AddAdjustment(PnlProductAdjustment adjustment)
    {
        _penalty = Accumulate(_penalty, adjustment.PenaltyAmount);
        _netRevenue = Accumulate(_netRevenue, adjustment.PenaltyAmount);
        _margin = Accumulate(_margin, adjustment.PenaltyAmount);
        _marginWithoutSale = Accumulate(_marginWithoutSale, adjustment.PenaltyAmount);
        _netRevenueWithMargin += adjustment.PenaltyAmount;

        if (!EarliestPeriodDate.HasValue || adjustment.PeriodDate < EarliestPeriodDate.Value)
        {
            EarliestPeriodDate = adjustment.PeriodDate;
        }

        if (!LatestPeriodDate.HasValue || adjustment.PeriodDate > LatestPeriodDate.Value)
        {
            LatestPeriodDate = adjustment.PeriodDate;
        }
    }

    public PnlSummaryRowView Build(
        PnlSummaryGroupBy groupBy,
        DateOnly periodStart,
        DateOnly periodEnd,
        bool isPartial)
    {
        bool byChannel = groupBy == PnlSummaryGroupBy.Channel;
        bool dimensionless = groupBy == PnlSummaryGroupBy.None;

        // A percentage is reported only when its own population is the whole group: otherwise the
        // figure would be correct for some lines and silently read as if it described all of them.
        bool taxMarginComplete = _lines > 0 && _linesWithTaxAdjustedMargin == _lines;

        return new PnlSummaryRowView
        {
            // The dimension decides which identifier the row carries: a product row must not
            // expose a channel as if it were a product, and vice versa. A dimensionless row
            // carries neither, and an empty identifier there is not an unresolved product.
            ProductId = !byChannel && !dimensionless ? GroupId : null,
            ChannelId = byChannel ? GroupId : null,
            IsUnlinkedProduct = !byChannel && !dimensionless && GroupId == null,
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            IsPartial = isPartial,
            Lines = _lines,
            RevenueAmount = _revenue,
            CommissionAmount = _commission,
            AcquiringAmount = _acquiring,
            DeliveryFeeAmount = _deliveryFee,
            RefundAmount = _refund,
            CompensationAmount = _compensation,
            PenaltyAmount = _penalty,
            NetRevenueAmount = _netRevenue,
            ProductionCostAmount = _productionCost,
            EstimatedTax = _estimatedTax,
            Margin = _margin,
            MarginFromSalesAmount = _marginFromSales,
            MarginWithoutSaleAmount = _marginWithoutSale,
            TaxAdjustedMargin = _taxAdjustedMargin,
            ContributionMarginPercent =
                PnlTaxCalculator.ContributionMarginPercent(_margin, _netRevenueWithMargin),
            TaxAdjustedContributionMarginPercent = taxMarginComplete
                ? PnlTaxCalculator.ContributionMarginPercent(_taxAdjustedMargin, _taxAdjustedNetRevenue)
                : null,
            ReturnOnSoldCostPercent =
                PnlTaxCalculator.ReturnOnSoldCostPercent(_margin, _productionCostWithMargin),
            QuantityOrdered = _quantityOrdered,
            QuantitySold = _quantitySold,
            LinesWithMargin = _linesWithMargin,
            LinesWithTaxAdjustedMargin = _linesWithTaxAdjustedMargin,
            RevenueWithMarginAmount = _revenueWithMargin,
            ProductionCostWithMarginAmount = _productionCostWithMargin,
            RevenueWithoutCostAmount = _revenueWithoutCost,
            NetRevenueWithMarginAmount = _netRevenueWithMargin,
            NetRevenueWithoutCostAmount = _netRevenueWithoutCost,
            RevenueWithTaxAdjustedMarginAmount = _taxAdjustedRevenue,
            NetRevenueWithTaxAdjustedMarginAmount = _taxAdjustedNetRevenue,
            // A group with no lines at all has no margin to be complete about, so an empty
            // period must not report itself as fully covered.
            IsMarginComplete = _lines > 0 && _linesWithMargin == _lines,
            IsTaxAdjustedMarginComplete = taxMarginComplete,
            ControlDifferenceAmount = _controlDifference,
            ProvisionalRevenueAmount = _provisionalRevenue,
            OverdueLines = _overdueLines,
            OverdueRevenueAmount = _overdueRevenue,
            ClosedWithExceptionRevenueAmount = _closedWithExceptionRevenue,
            CompletenessState = _worst,
        };
    }

    // The enum order is not an order of severity: a recorded exception is final, while an overdue
    // document is still missing, so the numeric value cannot be relied on.
    private static int Severity(PnlLineCompleteness state)
    {
        return state switch
        {
            PnlLineCompleteness.Overdue => 3,
            PnlLineCompleteness.Provisional => 2,
            PnlLineCompleteness.ClosedWithException => 1,
            _ => 0,
        };
    }

    private static PnlLineCompleteness StateOfSeverity(int severity)
    {
        return severity switch
        {
            3 => PnlLineCompleteness.Overdue,
            2 => PnlLineCompleteness.Provisional,
            1 => PnlLineCompleteness.ClosedWithException,
            _ => PnlLineCompleteness.Complete,
        };
    }

    // Sum over the values that are present, keeping the accumulator null while nothing is known:
    // an empty group of figures is unknown, not zero.
    private static decimal? Accumulate(decimal? accumulator, decimal? value)
    {
        if (!value.HasValue)
        {
            return accumulator;
        }

        return accumulator.HasValue ? accumulator.Value + value.Value : value.Value;
    }
}
