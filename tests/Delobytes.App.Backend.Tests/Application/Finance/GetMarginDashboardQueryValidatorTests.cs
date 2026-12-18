using System;
using Delobytes.App.Backend.Finance.Application.Queries;
using FluentValidation.TestHelper;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Finance;

/// <summary>Validation of the margin dashboard request ranges.</summary>
public class GetMarginDashboardQueryValidatorTests
{
    private readonly GetMarginDashboardQueryValidator _validator = new();

    [Fact]
    public void ValidQuery_HasNoErrors()
    {
        GetMarginDashboardQuery query = new()
        {
            Filter = new PnlQueryFilter
            {
                From = new DateOnly(2026, 8, 1),
                To = new DateOnly(2026, 8, 31),
            },
            ComparisonFrom = new DateOnly(2026, 7, 1),
            ComparisonTo = new DateOnly(2026, 7, 31),
        };

        TestValidationResult<GetMarginDashboardQuery> result = _validator.TestValidate(query);

        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void MissingPeriodDates_HaveErrors()
    {
        GetMarginDashboardQuery query = new() { Filter = new PnlQueryFilter() };

        TestValidationResult<GetMarginDashboardQuery> result = _validator.TestValidate(query);

        result.ShouldHaveValidationErrorFor(q => q.Filter.From);
        result.ShouldHaveValidationErrorFor(q => q.Filter.To);
    }

    [Fact]
    public void ReversedPeriod_HasError()
    {
        GetMarginDashboardQuery query = new()
        {
            Filter = new PnlQueryFilter
            {
                From = new DateOnly(2026, 8, 31),
                To = new DateOnly(2026, 8, 1),
            },
        };

        TestValidationResult<GetMarginDashboardQuery> result = _validator.TestValidate(query);

        result.ShouldHaveValidationErrorFor(q => q.Filter.To);
    }

    [Fact]
    public void HalfDefinedComparison_HasError()
    {
        GetMarginDashboardQuery query = new()
        {
            Filter = new PnlQueryFilter
            {
                From = new DateOnly(2026, 8, 1),
                To = new DateOnly(2026, 8, 31),
            },
            ComparisonFrom = new DateOnly(2026, 7, 1),
        };

        TestValidationResult<GetMarginDashboardQuery> result = _validator.TestValidate(query);

        result.ShouldHaveValidationErrorFor(q => q);
    }

    [Fact]
    public void ReversedComparison_HasError()
    {
        GetMarginDashboardQuery query = new()
        {
            Filter = new PnlQueryFilter
            {
                From = new DateOnly(2026, 8, 1),
                To = new DateOnly(2026, 8, 31),
            },
            ComparisonFrom = new DateOnly(2026, 7, 31),
            ComparisonTo = new DateOnly(2026, 7, 1),
        };

        TestValidationResult<GetMarginDashboardQuery> result = _validator.TestValidate(query);

        result.ShouldHaveValidationErrorFor(q => q.ComparisonTo);
    }
}
