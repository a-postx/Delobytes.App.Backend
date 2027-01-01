using FluentValidation;

namespace Delobytes.App.Backend.Finance.Application.Queries;

/// <summary>
/// Validates the parts of the margin dashboard request that do not depend on the stored data: the
/// presence, order and length of both ranges and the pairing of the comparison bounds. The series
/// covers the selected period at the requested bucket size, so no separate series bounds are accepted.
/// </summary>
public class GetMarginDashboardQueryValidator : AbstractValidator<GetMarginDashboardQuery>
{
    public GetMarginDashboardQueryValidator()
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
    }
}
