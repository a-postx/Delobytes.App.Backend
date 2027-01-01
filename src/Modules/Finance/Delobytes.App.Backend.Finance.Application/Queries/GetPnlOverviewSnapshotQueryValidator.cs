using FluentValidation;

namespace Delobytes.App.Backend.Finance.Application.Queries;

/// <summary>
/// Validates the overview snapshot request: both ranges are required, ordered and bounded by the
/// same year-of-days ceiling as the standalone overview, and the ranking slice is inside its cap.
/// </summary>
public class GetPnlOverviewSnapshotQueryValidator : AbstractValidator<GetPnlOverviewSnapshotQuery>
{
    public GetPnlOverviewSnapshotQueryValidator()
    {
        RuleFor(query => query.Filter.From)
            .NotNull()
            .WithMessage("Начало периода обязательно.");

        RuleFor(query => query.Filter.To)
            .NotNull()
            .WithMessage("Конец периода обязателен.");

        RuleFor(query => query.Filter.To)
            .Must((query, to) => to!.Value >= query.Filter.From!.Value)
            .WithMessage("Дата окончания периода не может быть раньше даты начала.")
            .When(query => query.Filter.From.HasValue && query.Filter.To.HasValue);

        RuleFor(query => query.Filter.To)
            .Must((query, to) => PnlPeriodBuckets.Count(
                query.Filter.From!.Value,
                to!.Value,
                PnlPeriodGranularity.Day) <= PnlPeriodBuckets.MaxPeriods)
            .WithMessage($"Период не может превышать {PnlPeriodBuckets.MaxPeriods} дней.")
            .When(query => query.Filter.From.HasValue && query.Filter.To.HasValue);

        RuleFor(query => query)
            .Must(query => query.ComparisonFrom.HasValue == query.ComparisonTo.HasValue)
            .WithMessage("Укажите либо обе даты периода сравнения, либо ни одной.");

        RuleFor(query => query.ComparisonTo)
            .Must((query, to) => to!.Value >= query.ComparisonFrom!.Value)
            .WithMessage("Дата окончания периода не может быть раньше даты начала.")
            .When(query => query.ComparisonFrom.HasValue && query.ComparisonTo.HasValue);

        RuleFor(query => query.ComparisonTo)
            .Must((query, to) => PnlPeriodBuckets.Count(
                query.ComparisonFrom!.Value,
                to!.Value,
                PnlPeriodGranularity.Day) <= PnlPeriodBuckets.MaxPeriods)
            .WithMessage($"Период сравнения не может превышать {PnlPeriodBuckets.MaxPeriods} дней.")
            .When(query => query.ComparisonFrom.HasValue && query.ComparisonTo.HasValue);

        RuleFor(query => query.RankingTake)
            .InclusiveBetween(1, GetPnlProductRankingQuery.MaxTake)
            .WithMessage($"Количество строк рейтинга должно быть от 1 до {GetPnlProductRankingQuery.MaxTake}.");

        RuleFor(query => query.Filter.ProductIds)
            .Must(ids => ids == null || ids.Length <= PnlQueryFilter.MaxProductIds)
            .WithMessage($"За один запрос можно запросить не более {PnlQueryFilter.MaxProductIds} товаров.");

        RuleFor(query => query.Filter)
            .Must(filter => !(filter.ProductId.HasValue && filter.ProductIds is { Length: > 0 }))
            .WithMessage("Укажите либо productId, либо productIds, но не оба параметра.");
    }
}
