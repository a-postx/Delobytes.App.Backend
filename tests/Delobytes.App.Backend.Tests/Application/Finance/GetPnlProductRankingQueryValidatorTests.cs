using Delobytes.App.Backend.Finance.Application.Queries;
using FluentAssertions;
using FluentValidation.TestHelper;

namespace Delobytes.App.Backend.Tests.Application.Finance;

/// <summary>
/// The ranking folds every line of the range into product groups, so the request must carry a
/// bounded range no longer than a year of days.
/// </summary>
public class GetPnlProductRankingQueryValidatorTests
{
    private readonly GetPnlProductRankingQueryValidator _validator = new();

    [Fact]
    public void ValidQuery_HasNoErrors()
    {
        GetPnlProductRankingQuery query = Query(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31));

        TestValidationResult<GetPnlProductRankingQuery> result = _validator.TestValidate(query);

        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void MissingPeriodDates_HaveErrors()
    {
        TestValidationResult<GetPnlProductRankingQuery> result =
            _validator.TestValidate(new GetPnlProductRankingQuery());

        result.ShouldHaveValidationErrorFor(q => q.Filter.From);
        result.ShouldHaveValidationErrorFor(q => q.Filter.To);
    }

    [Fact]
    public void ReversedPeriod_HasError()
    {
        GetPnlProductRankingQuery query = Query(new DateOnly(2026, 2, 1), new DateOnly(2026, 1, 1));

        TestValidationResult<GetPnlProductRankingQuery> result = _validator.TestValidate(query);

        result.ShouldHaveValidationErrorFor(q => q.Filter.To);
    }

    [Fact]
    public void PeriodOf366Days_IsAllowed()
    {
        GetPnlProductRankingQuery query = Query(new DateOnly(2026, 1, 1), new DateOnly(2027, 1, 1));

        _validator.Validate(query).IsValid.Should().BeTrue();
    }

    [Fact]
    public void PeriodOf367Days_IsRejected()
    {
        GetPnlProductRankingQuery query = Query(new DateOnly(2026, 1, 1), new DateOnly(2027, 1, 2));

        TestValidationResult<GetPnlProductRankingQuery> result = _validator.TestValidate(query);

        result.ShouldHaveValidationErrorFor(q => q.Filter.To);
    }

    private static GetPnlProductRankingQuery Query(DateOnly from, DateOnly to)
    {
        return new GetPnlProductRankingQuery
        {
            Filter = new PnlQueryFilter { From = from, To = to },
        };
    }
}
