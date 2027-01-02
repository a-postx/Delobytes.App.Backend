using FluentValidation;

namespace Delobytes.App.Backend.Finance.Application.Queries;

/// <summary>
/// Validates the P&amp;L matrix request: both bounds are required and ordered, the granularity is
/// week or month, and the period axis stays within the shared summary limit.
/// </summary>
public class GetPnlPeriodsQueryValidator : AbstractValidator<GetPnlPeriodsQuery>
{
    public GetPnlPeriodsQueryValidator()
    {
        RuleFor(query => query.Granularity)
            .Must(granularity => granularity == PnlPeriodGranularity.Week
                || granularity == PnlPeriodGranularity.Month)
            .WithMessage("Гранулярность должна быть week или month.");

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
                query.Granularity) <= PnlPeriodBuckets.MaxPeriods)
            .WithMessage($"Период не может превышать {PnlPeriodBuckets.MaxPeriods} периодов выбранной гранулярности.")
            .When(query => query.Filter.From.HasValue && query.Filter.To.HasValue);
    }
}
