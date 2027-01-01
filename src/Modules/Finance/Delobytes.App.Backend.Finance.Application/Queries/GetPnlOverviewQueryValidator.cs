using FluentValidation;

namespace Delobytes.App.Backend.Finance.Application.Queries;

/// <summary>
/// Validates the parts of the overview request that do not depend on the stored data: the presence
/// and order of both ranges, their length and the pairing of the comparison bounds. The overview
/// folds every line of the range, so both ranges must be bounded and no longer than a year of days.
/// </summary>
public class GetPnlOverviewQueryValidator : AbstractValidator<GetPnlOverviewQuery>
{
    public GetPnlOverviewQueryValidator()
    {
        RuleFor(query => query.Filter.From)
            .NotNull()
            .WithMessage("Начало периода обязательно.");

        RuleFor(query => query.Filter.To)
            .NotNull()
            .WithMessage("Конец периода обязателен.");

        // The trailing When() guards each chain, so Must() runs only with both dates present and
        // the null-forgiving operators below are safe.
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
    }
}
