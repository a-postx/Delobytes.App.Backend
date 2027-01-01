using Delobytes.App.Backend.Finance.Application.Queries;
using FluentAssertions;
using FluentValidation.TestHelper;

namespace Delobytes.App.Backend.Tests.Application.Finance;

/// <summary>
/// The overview folds every line of both ranges, so the request must carry bounded ranges no longer
/// than a year of days and a complete pair of comparison bounds.
/// </summary>
public class GetPnlOverviewQueryValidatorTests
{
    private readonly GetPnlOverviewQueryValidator _validator = new();

    [Fact]
    public void ValidQuery_HasNoErrors()
    {
        GetPnlOverviewQuery query = new()
        {
            Filter = new PnlQueryFilter
            {
                From = new DateOnly(2026, 8, 1),
                To = new DateOnly(2026, 8, 31),
            },
            ComparisonFrom = new DateOnly(2026, 7, 1),
            ComparisonTo = new DateOnly(2026, 7, 31),
        };

        TestValidationResult<GetPnlOverviewQuery> result = _validator.TestValidate(query);

        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void MissingPeriodDates_HaveErrors()
    {
        GetPnlOverviewQuery query = new() { Filter = new PnlQueryFilter() };

        TestValidationResult<GetPnlOverviewQuery> result = _validator.TestValidate(query);

        result.ShouldHaveValidationErrorFor(q => q.Filter.From);
        result.ShouldHaveValidationErrorFor(q => q.Filter.To);
    }

    [Fact]
    public void ReversedPeriod_HasError()
    {
        GetPnlOverviewQuery query = new()
        {
            Filter = new PnlQueryFilter
            {
                From = new DateOnly(2026, 8, 31),
                To = new DateOnly(2026, 8, 1),
            },
        };

        TestValidationResult<GetPnlOverviewQuery> result = _validator.TestValidate(query);

        result.ShouldHaveValidationErrorFor(q => q.Filter.To);
    }

    [Fact]
    public void PeriodOf366Days_IsAllowed()
    {
        GetPnlOverviewQuery query = new()
        {
            Filter = new PnlQueryFilter
            {
                From = new DateOnly(2026, 1, 1),
                To = new DateOnly(2027, 1, 1),
            },
        };

        _validator.Validate(query).IsValid.Should().BeTrue();
    }

    [Fact]
    public void PeriodOf367Days_IsRejected()
    {
        GetPnlOverviewQuery query = new()
        {
            Filter = new PnlQueryFilter
            {
                From = new DateOnly(2026, 1, 1),
                To = new DateOnly(2027, 1, 2),
            },
        };

        TestValidationResult<GetPnlOverviewQuery> result = _validator.TestValidate(query);

        result.ShouldHaveValidationErrorFor(q => q.Filter.To);
    }

    [Fact]
    public void HalfDefinedComparison_HasError()
    {
        GetPnlOverviewQuery query = new()
        {
            Filter = new PnlQueryFilter
            {
                From = new DateOnly(2026, 8, 1),
                To = new DateOnly(2026, 8, 31),
            },
            ComparisonFrom = new DateOnly(2026, 7, 1),
        };

        TestValidationResult<GetPnlOverviewQuery> result = _validator.TestValidate(query);

        result.ShouldHaveValidationErrorFor(q => q);
    }

    [Fact]
    public void ComparisonOf367Days_IsRejected()
    {
        GetPnlOverviewQuery query = new()
        {
            Filter = new PnlQueryFilter
            {
                From = new DateOnly(2026, 8, 1),
                To = new DateOnly(2026, 8, 31),
            },
            ComparisonFrom = new DateOnly(2025, 1, 1),
            ComparisonTo = new DateOnly(2026, 1, 2),
        };

        TestValidationResult<GetPnlOverviewQuery> result = _validator.TestValidate(query);

        result.ShouldHaveValidationErrorFor(q => q.ComparisonTo);
    }
}
