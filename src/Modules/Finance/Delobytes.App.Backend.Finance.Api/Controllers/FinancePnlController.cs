using Delobytes.App.Backend.Finance.Application.Commands;
using Delobytes.App.Backend.Finance.Application.ProductTable;
using Delobytes.App.Backend.Finance.Application.Queries;
using Delobytes.App.Backend.Finance.Application.Ranking;
using Delobytes.App.Backend.Finance.Application.ReadModels;
using FluentValidation;
using FluentValidation.Results;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Delobytes.App.Backend.Finance.Api.Controllers;

/// <summary>
/// Read endpoints of the P&amp;L model.
/// </summary>
[ApiController]
[Route("api/finance")]
[Authorize]
public class FinancePnlController : ControllerBase
{
    private readonly IMediator _mediator;

    public FinancePnlController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Returns P&amp;L lines with filters, sorting and keyset paging. The page is ordered by the
    /// requested key, newest period first by default; a continuation token only continues the
    /// ordering that produced it.
    /// </summary>
    [HttpGet("pnl-lines")]
    [ProducesResponseType(typeof(PnlLinesResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<PnlLinesResponse>> GetLines(
        [FromQuery] Guid? channelId,
        [FromQuery] Guid? productId,
        [FromQuery] Guid[]? productIds,
        [FromQuery] Guid? channelProductId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? state,
        [FromQuery] string? completeness,
        [FromQuery] string? sortBy,
        [FromQuery] string? sortDir,
        [FromQuery] int take,
        [FromQuery] string? continuationToken,
        CancellationToken cancellationToken)
    {
        ValidateCompleteness(completeness);

        PnlLineSortKey parsedSortBy = PnlLineSortKey.Date;

        if (sortBy != null
            && (!Enum.TryParse(sortBy, ignoreCase: true, out parsedSortBy)
                || !Enum.IsDefined(parsedSortBy)))
        {
            throw new ValidationException(
                new[]
                {
                    new ValidationFailure(nameof(sortBy), "Сортировка должна быть одной из: date, margin."),
                });
        }

        bool descending = true;

        if (sortDir != null)
        {
            if (!string.Equals(sortDir, "asc", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase))
            {
                throw new ValidationException(
                    new[]
                    {
                        new ValidationFailure(nameof(sortDir), "Направление сортировки должно быть asc или desc."),
                    });
            }

            descending = !string.Equals(sortDir, "asc", StringComparison.OrdinalIgnoreCase);
        }

        PnlLinesResponse response = await _mediator.Send(
            new GetPnlLinesQuery
            {
                Filter = new PnlQueryFilter
                {
                    ChannelId = channelId,
                    ProductId = productId,
                    ProductIds = productIds,
                    ChannelProductId = channelProductId,
                    From = from,
                    To = to,
                    State = state,
                    Completeness = completeness,
                },
                Sort = new PnlLineSort { Key = parsedSortBy, Descending = descending },
                Take = take <= 0 ? 100 : take,
                ContinuationToken = continuationToken,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Returns the summary by product, by channel or with no dimension, and by period. A granularity
    /// of <c>total</c> reports the whole requested range as one period; with a <c>groupBy</c> of
    /// <c>none</c> the whole range collapses into a single row.
    /// </summary>
    [HttpGet("pnl-summary")]
    [ProducesResponseType(typeof(PnlSummaryResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<PnlSummaryResponse>> GetSummary(
        [FromQuery] Guid? channelId,
        [FromQuery] Guid? productId,
        [FromQuery] Guid[]? productIds,
        [FromQuery] Guid? channelProductId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? granularity,
        [FromQuery] string? groupBy,
        [FromQuery] string? completeness,
        CancellationToken cancellationToken)
    {
        PnlPeriodGranularity parsedGranularity = PnlPeriodGranularity.Day;

        if (granularity != null)
        {
            if (!Enum.TryParse(granularity, ignoreCase: true, out parsedGranularity)
                || !Enum.IsDefined(parsedGranularity))
            {
                throw new ValidationException(
                    new[]
                    {
                        new ValidationFailure(
                            nameof(granularity),
                            "Гранулярность должна быть одной из: day, week, month, total."),
                    });
            }
        }

        PnlSummaryGroupBy parsedGroupBy = PnlSummaryGroupBy.Product;

        if (groupBy != null)
        {
            if (!Enum.TryParse(groupBy, ignoreCase: true, out parsedGroupBy)
                || !Enum.IsDefined(parsedGroupBy))
            {
                throw new ValidationException(
                    new[]
                    {
                        new ValidationFailure(
                            nameof(groupBy),
                            "Группировка должна быть одной из: product, channel, none."),
                    });
            }
        }

        ValidateCompleteness(completeness);

        PnlSummaryResponse response = await _mediator.Send(
            new GetPnlSummaryQuery
            {
                Filter = new PnlQueryFilter
                {
                    ChannelId = channelId,
                    ProductId = productId,
                    ProductIds = productIds,
                    ChannelProductId = channelProductId,
                    From = from,
                    To = to,
                    Completeness = completeness,
                },
                Granularity = parsedGranularity,
                GroupBy = parsedGroupBy,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Returns the whole overview of a period in one response: the totals, their movement against
    /// the comparison range, the channels with their own figures, and the remarks a reader should
    /// see before them. The period is folded once along every dimension shown, so the blocks of the
    /// page cannot disagree about the same line. An omitted <c>completeness</c> means <c>all</c>:
    /// the overview is the full picture, and its totals are what the reader reconciles.
    /// </summary>
    [HttpGet("overview")]
    [ProducesResponseType(typeof(PnlOverviewResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<PnlOverviewResponse>> GetOverview(
        [FromQuery] Guid? channelId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] DateOnly? compareFrom,
        [FromQuery] DateOnly? compareTo,
        [FromQuery] string? completeness,
        CancellationToken cancellationToken)
    {
        (DateOnly periodFrom, DateOnly periodTo) = PnlPeriodQuery.Require(from, to);

        ValidateCompleteness(completeness);

        PnlOverviewResponse response = await _mediator.Send(
            new GetPnlOverviewQuery
            {
                Filter = new PnlQueryFilter
                {
                    ChannelId = channelId,
                    From = periodFrom,
                    To = periodTo,
                    Completeness = string.IsNullOrWhiteSpace(completeness)
                        ? PnlCompletenessFilter.All
                        : completeness,
                },
                ComparisonFrom = compareFrom,
                ComparisonTo = compareTo,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Returns the whole overview page in one repeatable-read snapshot: the overview with its
    /// comparison, the dynamics series at the requested granularity and both product rankings.
    /// </summary>
    [HttpGet("overview-snapshot")]
    [ProducesResponseType(typeof(PnlOverviewSnapshotResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<PnlOverviewSnapshotResponse>> GetOverviewSnapshot(
        [FromQuery] Guid? channelId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] DateOnly? compareFrom,
        [FromQuery] DateOnly? compareTo,
        [FromQuery] string? granularity,
        [FromQuery] string? completeness,
        [FromQuery] int? take,
        [FromQuery] string? coverage,
        CancellationToken cancellationToken)
    {
        (DateOnly periodFrom, DateOnly periodTo) = PnlPeriodQuery.Require(from, to);

        ValidateCompleteness(completeness);

        PnlPeriodGranularity parsedGranularity = PnlPeriodGranularity.Day;

        if (granularity != null
            && (!Enum.TryParse(granularity, ignoreCase: true, out parsedGranularity)
                || !Enum.IsDefined(parsedGranularity)))
        {
            throw new ValidationException(
                new[]
                {
                    new ValidationFailure(
                        nameof(granularity),
                        "Гранулярность должна быть одной из: day, week, month, total."),
                });
        }

        PnlRankingCoverage parsedCoverage = PnlRankingCoverage.Complete;

        if (coverage != null
            && (!Enum.TryParse(coverage, ignoreCase: true, out parsedCoverage)
                || !Enum.IsDefined(parsedCoverage)))
        {
            throw new ValidationException(
                new[]
                {
                    new ValidationFailure(nameof(coverage), "Покрытие должно быть одним из: any, complete."),
                });
        }

        PnlOverviewSnapshotResponse response = await _mediator.Send(
            new GetPnlOverviewSnapshotQuery
            {
                Filter = new PnlQueryFilter
                {
                    ChannelId = channelId,
                    From = periodFrom,
                    To = periodTo,
                    Completeness = string.IsNullOrWhiteSpace(completeness)
                        ? PnlCompletenessFilter.All
                        : completeness,
                },
                ComparisonFrom = compareFrom,
                ComparisonTo = compareTo,
                Granularity = parsedGranularity,
                RankingTake = take ?? 5,
                RankingCoverage = parsedCoverage,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Returns the management P&amp;L statement as a matrix of week or month columns plus the total
    /// column and the dynamics series. Every column carries the dates included in the requested
    /// range so a link to the overview can open exactly the period the column shows.
    /// </summary>
    [HttpGet("pnl-periods")]
    [ProducesResponseType(typeof(PnlPeriodsResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<PnlPeriodsResponse>> GetPeriods(
        [FromQuery] Guid? channelId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? granularity,
        CancellationToken cancellationToken)
    {
        (DateOnly periodFrom, DateOnly periodTo) = PnlPeriodQuery.Require(from, to);

        PnlPeriodGranularity parsedGranularity = PnlPeriodGranularity.Month;

        if (granularity != null
            && (!Enum.TryParse(granularity, ignoreCase: true, out parsedGranularity)
                || (parsedGranularity != PnlPeriodGranularity.Week
                    && parsedGranularity != PnlPeriodGranularity.Month)))
        {
            throw new ValidationException(
                new[]
                {
                    new ValidationFailure(
                        nameof(granularity),
                        "Гранулярность должна быть одной из: week, month."),
                });
        }

        PnlPeriodsResponse response = await _mediator.Send(
            new GetPnlPeriodsQuery
            {
                Filter = new PnlQueryFilter
                {
                    ChannelId = channelId,
                    From = periodFrom,
                    To = periodTo,
                },
                Granularity = parsedGranularity,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Returns the products ranked by one metric over the whole requested range. A ranking has no
    /// period or grouping axis: one row per product, <c>rank</c> assigned from 1, and the counts of
    /// the population the slice was taken from. A row without the ranked metric never enters the
    /// ranking, so <c>rankedRows</c> can be smaller than <c>totalRows</c>.
    /// </summary>
    [HttpGet("pnl-product-ranking")]
    [ProducesResponseType(typeof(PnlProductRankingResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<PnlProductRankingResponse>> GetProductRanking(
        [FromQuery] Guid? channelId,
        [FromQuery] Guid? channelProductId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? completeness,
        [FromQuery] string? sortBy,
        [FromQuery] string? sortDir,
        [FromQuery] int? take,
        [FromQuery] string? coverage,
        [FromQuery] decimal? minRevenue,
        CancellationToken cancellationToken)
    {
        ValidateCompleteness(completeness);

        PnlRankingSortKey parsedSortBy = PnlRankingSortKey.Margin;

        if (sortBy != null
            && (!Enum.TryParse(sortBy, ignoreCase: true, out parsedSortBy)
                || !Enum.IsDefined(parsedSortBy)))
        {
            throw new ValidationException(
                new[]
                {
                    new ValidationFailure(
                        nameof(sortBy),
                        "Сортировка должна быть одной из: margin, contributionMarginPercent, revenue, netRevenue, quantitySold, quantityOrdered."),
                });
        }

        bool descending = true;

        if (sortDir != null)
        {
            if (!string.Equals(sortDir, "asc", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase))
            {
                throw new ValidationException(
                    new[]
                    {
                        new ValidationFailure(nameof(sortDir), "Направление сортировки должно быть asc или desc."),
                    });
            }

            descending = !string.Equals(sortDir, "asc", StringComparison.OrdinalIgnoreCase);
        }

        PnlRankingCoverage parsedCoverage = PnlRankingCoverage.Complete;

        if (coverage != null
            && (!Enum.TryParse(coverage, ignoreCase: true, out parsedCoverage)
                || !Enum.IsDefined(parsedCoverage)))
        {
            throw new ValidationException(
                new[]
                {
                    new ValidationFailure(nameof(coverage), "Покрытие должно быть одним из: any, complete."),
                });
        }

        PnlProductRankingResponse response = await _mediator.Send(
            new GetPnlProductRankingQuery
            {
                Filter = new PnlQueryFilter
                {
                    ChannelId = channelId,
                    ChannelProductId = channelProductId,
                    From = from,
                    To = to,
                    Completeness = completeness,
                },
                SortBy = parsedSortBy,
                Descending = descending,
                Take = take ?? GetPnlProductRankingQuery.DefaultTake,
                Coverage = parsedCoverage,
                MinRevenue = minRevenue,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Returns one page of the product table: the products of the range with their economy,
    /// filtered by segment and SKU search, ordered and sliced by the server. The response also
    /// carries the counters, the summary and the sales without a catalogue link.
    /// </summary>
    [HttpGet("pnl-products")]
    [ProducesResponseType(typeof(PnlProductTableResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<PnlProductTableResponse>> GetProducts(
        [FromQuery] Guid? channelId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? completeness,
        [FromQuery] string? segment,
        [FromQuery] string? search,
        [FromQuery] string? sortBy,
        [FromQuery] string? sortDir,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        (DateOnly periodFrom, DateOnly periodTo) = PnlPeriodQuery.Require(from, to);

        ValidateCompleteness(completeness);

        PnlProductSegment parsedSegment = PnlProductSegment.All;

        if (segment != null
            && (!Enum.TryParse(segment, ignoreCase: true, out parsedSegment)
                || !Enum.IsDefined(parsedSegment)))
        {
            throw new ValidationException(
                new[]
                {
                    new ValidationFailure(
                        nameof(segment),
                        "Сегмент должен быть одним из: all, loss, withoutCost."),
                });
        }

        PnlProductSortKey parsedSortBy = PnlProductSortKey.Margin;

        if (sortBy != null
            && (!Enum.TryParse(sortBy, ignoreCase: true, out parsedSortBy)
                || !Enum.IsDefined(parsedSortBy)))
        {
            throw new ValidationException(
                new[]
                {
                    new ValidationFailure(
                        nameof(sortBy),
                        "Сортировка должна быть одной из: sku, revenue, deductions, netRevenue, soldCost, margin, contributionMarginPercent, returnOnSoldCostPercent, quantitySold, buyoutPercent."),
                });
        }

        bool descending = true;

        if (sortDir != null)
        {
            if (!string.Equals(sortDir, "asc", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase))
            {
                throw new ValidationException(
                    new[]
                    {
                        new ValidationFailure(nameof(sortDir), "Направление сортировки должно быть asc или desc."),
                    });
            }

            descending = !string.Equals(sortDir, "asc", StringComparison.OrdinalIgnoreCase);
        }

        PnlProductTableResponse response = await _mediator.Send(
            new GetPnlProductTableQuery
            {
                Filter = new PnlQueryFilter
                {
                    ChannelId = channelId,
                    From = periodFrom,
                    To = periodTo,
                    Completeness = completeness,
                },
                Segment = parsedSegment,
                Search = search,
                SortBy = parsedSortBy,
                Descending = descending,
                Page = page ?? 1,
                PageSize = pageSize ?? GetPnlProductTableQuery.DefaultPageSize,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Returns the product sheet: the product over the range, its channels and the documents it
    /// still waits for. An unknown product or a product without lines answers 200 with no product.
    /// </summary>
    [HttpGet("pnl-products/{productId:guid}")]
    [ProducesResponseType(typeof(PnlProductDetailsResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<PnlProductDetailsResponse>> GetProductDetails(
        [FromRoute] Guid productId,
        [FromQuery] Guid? channelId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? completeness,
        CancellationToken cancellationToken)
    {
        (DateOnly periodFrom, DateOnly periodTo) = PnlPeriodQuery.Require(from, to);

        ValidateCompleteness(completeness);

        PnlProductDetailsResponse response = await _mediator.Send(
            new GetPnlProductDetailsQuery
            {
                ProductId = productId,
                Filter = new PnlQueryFilter
                {
                    ChannelId = channelId,
                    From = periodFrom,
                    To = periodTo,
                    Completeness = completeness,
                },
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Re-requests production costs for sold lines of a period as of their sale date.
    /// </summary>
    [HttpPost("pnl-sale-costs/backfill")]
    [ProducesResponseType(typeof(SaleCostBackfillResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<SaleCostBackfillResult>> BackfillSaleCosts(
        [FromQuery] Guid? channelId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        CancellationToken cancellationToken)
    {
        (DateOnly periodFrom, DateOnly periodTo) = PnlPeriodQuery.Require(from, to);

        SaleCostBackfillResult result = await _mediator.Send(
            new BackfillSaleCostsCommand
            {
                ChannelId = channelId,
                From = periodFrom,
                To = periodTo,
            },
            cancellationToken);

        return Ok(result);
    }

    /// <summary>
    /// Returns the period diagnostics: unattributed journal entries, ambiguous attributions and the
    /// aggregate control difference.
    /// </summary>
    [HttpGet("diagnostics")]
    [ProducesResponseType(typeof(PnlDiagnosticsResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<PnlDiagnosticsResult>> GetDiagnostics(
        [FromQuery] Guid? channelId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        CancellationToken cancellationToken)
    {
        (DateOnly periodFrom, DateOnly periodTo) = PnlPeriodQuery.Require(from, to);

        PnlDiagnosticsResult response = await _mediator.Send(
            new GetPnlDiagnosticsQuery { ChannelId = channelId, From = periodFrom, To = periodTo },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Returns the per-channel feed freshness: when each channel last delivered a batch and when its
    /// figures last changed. It takes no period filter on purpose вЂ” the age of the data is a property
    /// of the feed, not of the range the dashboard shows.
    /// </summary>
    [HttpGet("freshness")]
    [ProducesResponseType(typeof(PnlFeedFreshnessResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<PnlFeedFreshnessResponse>> GetFreshness(CancellationToken cancellationToken)
    {
        PnlFeedFreshnessResponse response = await _mediator.Send(
            new GetPnlFeedFreshnessQuery(),
            cancellationToken);

        return Ok(response);
    }

    private static void ValidateCompleteness(string? completeness)
    {
        if (PnlCompletenessFilter.TryParse(completeness, out _))
        {
            return;
        }

        throw new ValidationException(
            new[]
            {
                new ValidationFailure(
                    nameof(completeness),
                    $"Полнота должна быть одной из: {string.Join(", ", PnlCompletenessFilter.AcceptedValues)}."),
            });
    }
}
