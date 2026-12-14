using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Sales.Infrastructure.Persistence;
using Delobytes.App.Backend.Sales.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Infrastructure.Sales;

/// <summary>
/// Guards the translation of the per-day order aggregation into SQL. The chart and the KPI
/// widgets must receive one row per local day, not one row per order line, and the local day must
/// be resolved by PostgreSQL (AT TIME ZONE), not by the client.
/// </summary>
public class OrderStatsRepositorySqlTests
{
    private static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ChannelId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTimeOffset FromUtc = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset ToUtcExclusive = new(2026, 12, 31, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void BuildDailyTotalsQuery_GroupsInSqlByTheTenantLocalDay()
    {
        // Arrange
        using SalesDbContext context = CreateContext();
        OrderStatsRepository repository = new(context);

        // Act
        string sql = repository.BuildDailyTotalsQuery(
            FromUtc,
            ToUtcExclusive,
            "RUB",
            ChannelId,
            "Europe/Moscow").ToQueryString();

        // Assert: the local day is computed by PostgreSQL and the aggregation runs there too.
        sql.Should().Contain("FROM sales.\"OrderLines\"");
        sql.Should().Contain("AT TIME ZONE @timeZoneId");
        sql.Should().Contain("date_trunc('day'");
        sql.Should().Contain("GROUP BY");
        sql.Should().Contain("count(DISTINCT");
        sql.Should().Contain("sum(");
    }

    [Fact]
    public void BuildDailyTotalsQuery_ProjectsTheDayAsADate()
    {
        // Arrange
        using SalesDbContext context = CreateContext();
        OrderStatsRepository repository = new(context);

        // Act
        string sql = repository.BuildDailyTotalsQuery(
            FromUtc,
            ToUtcExclusive,
            "RUB",
            null,
            "Europe/Moscow").ToQueryString();

        // Assert: the group key is cast back to date so the column maps to DateOnly.
        sql.Should().Contain("::date");
    }

    [Fact]
    public void BuildDailyTotalsQuery_KeepsTheTenantFilterFromTheGlobalQueryFilter()
    {
        // Arrange
        using SalesDbContext context = CreateContext();
        OrderStatsRepository repository = new(context);

        // Act
        string sql = repository.BuildDailyTotalsQuery(
            FromUtc,
            ToUtcExclusive,
            "RUB",
            null,
            "Europe/Moscow").ToQueryString();

        // Assert: tenant isolation is not re-implemented in the query.
        sql.Should().Contain("\"TenantId\" = @ef_filter__TenantId");
    }

    [Fact]
    public void BuildDailyTotalsQuery_TranslatesCurrencyCancellationChannelAndWindowToSql()
    {
        // Arrange
        using SalesDbContext context = CreateContext();
        OrderStatsRepository repository = new(context);

        // Act
        string sql = repository.BuildDailyTotalsQuery(
            FromUtc,
            ToUtcExclusive,
            "RUB",
            ChannelId,
            "Europe/Moscow").ToQueryString();

        // Assert
        sql.Should().Contain("NOT (o.\"IsCancelled\")");
        sql.Should().Contain("\"Currency\" = @currency");
        sql.Should().Contain("\"ChannelId\" = @");
        sql.Should().Contain("\"OrderDate\" >= @fromUtc");
        sql.Should().Contain("\"OrderDate\" < @toUtcExclusive");
        sql.Should().NotContain("LIMIT");
    }

    private static SalesDbContext CreateContext()
    {
        DbContextOptions<SalesDbContext> options = new DbContextOptionsBuilder<SalesDbContext>()
            .UseNpgsql("Host=localhost;Database=sales;Username=test;Password=test")
            .Options;

        return new SalesDbContext(options, CreateTenantContext());
    }

    private static ITenantContext CreateTenantContext()
    {
        Mock<ITenantContext> tenant = new();
        tenant.SetupGet(t => t.TenantId).Returns(TenantId);
        return tenant.Object;
    }
}
