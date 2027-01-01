using Delobytes.App.Backend.Finance.Infrastructure.Persistence.Stores;
using FluentAssertions;

namespace Delobytes.App.Backend.Tests.Infrastructure.Finance;

/// <summary>
/// Guards the write predicate of <see cref="OrderLineCostStore"/>. "Newer wins" has to be decided
/// inside the database write: a client-side comparison would let two consumers that resolved the
/// same line overwrite each other, and an equal <c>ResolvedAt</c> must stay a no-op.
/// </summary>
public class OrderLineCostStoreSqlTests
{
    [Fact]
    public void UpsertNewerSql_ComparesResolvedAtStrictly()
    {
        string sql = OrderLineCostStore.UpsertNewerSql;

        sql.Should().Contain("ON CONFLICT (\"OrderLineId\") DO UPDATE");
        sql.Should().Contain("stored.\"ResolvedAt\" < EXCLUDED.\"ResolvedAt\"");
        sql.Should().NotContain("stored.\"ResolvedAt\" <= EXCLUDED.\"ResolvedAt\"");
        sql.Should().Contain("stored.\"TenantId\" = EXCLUDED.\"TenantId\"");
        sql.Should().Contain("RETURNING \"OrderLineId\"");
    }

    [Fact]
    public void UpsertNewerSql_DoesNotGuardOnRowVersion()
    {
        // xmin cannot order two results produced by different consumers, so it must not appear in the
        // predicate; a guard on it would make the write depend on update order instead of ResolvedAt.
        string sql = OrderLineCostStore.UpsertNewerSql;

        sql.Should().NotContain("xmin");
        sql.Should().NotContain("\"RowVersion\"");
    }
}
