using System.Data.Common;
using System.Reflection;
using Delobytes.App.Backend.Billing.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Finance.Infrastructure.Persistence;
using Delobytes.App.Backend.Finance.Infrastructure.Persistence.Stores;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Integrations.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Notifications.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Tests.ArchTests;

/// <summary>
/// Raw SQL and direct ADO.NET/Dapper access bypass the EF Core tenant query filter. Every such call
/// in production code must be deliberate and listed here with its reason; any new bypass fails the
/// test run.
/// </summary>
public class RawSqlAllowlistTests
{
    // Key: "Namespace.Type.Method", value: expected number of raw SQL / direct database calls.
    private static readonly Dictionary<string, int> AllowedUsages = new(StringComparer.Ordinal)
    {
        // Outbox claim needs FOR UPDATE SKIP LOCKED, which LINQ cannot express; EmailMessage is not
        // tenant-scoped.
        [MethodKey(typeof(EmailMessageRepository), nameof(EmailMessageRepository.BuildClaimQuery))] = 1,

        // Advisory lock takes no table data and the throttle table is not tenant-scoped.
        [MethodKey(typeof(WildberriesMethodThrottleRepository), nameof(WildberriesMethodThrottleRepository.MutateAsync))] = 1,

        // Advisory lock takes no table data; the per-user session creation guard is not tenant-scoped.
        [MethodKey(typeof(SessionRepository), nameof(SessionRepository.LockUserSessionCreationAsync))] = 1,

        // Advisory locks serialize quota checks per tenant; they take no table data.
        [MethodKey(typeof(TenantMembershipRepository), nameof(TenantMembershipRepository.LockSeatQuotaAsync))] = 1,
        [MethodKey(typeof(ConnectionRepository), nameof(ConnectionRepository.LockConnectionQuotaAsync))] = 1,

        // Locks sequences by identifiers already loaded through the tenant-filtered EF query.
        [MethodKey(typeof(NumberingSequenceStore), nameof(NumberingSequenceStore.LockSequencesAsync))] = 1,

        // Advisory transaction lock serializes global invoice sequence allocation per sequence
        // name; the billing sequence table is not tenant-scoped.
        [MethodKey(typeof(BillingSequenceStore), "LockSequenceAsync")] = 1,

        // Repeatable-read page snapshot needs SET TRANSACTION READ ONLY, which LINQ cannot express;
        // the statement touches no table data.
        [MethodKey(typeof(FinanceReadSnapshot), nameof(FinanceReadSnapshot.BeginAsync))] = 1,

        // Batch guarded upsert needs INSERT ... ON CONFLICT ... DO UPDATE ... RETURNING, which LINQ
        // cannot express; ResolvedAt and TenantId are checked inside the write itself.
        [MethodKey(typeof(OrderLineCostStore), nameof(OrderLineCostStore.UpsertNewerAsync))] = 1,

        // Batched summary aggregation needs a GROUP BY over the tax profile CASE expression, which
        // LINQ cannot project into a single grouped query; tenantId is an explicit SQL parameter.
        [MethodKey(typeof(PnlReadStore), nameof(PnlReadStore.GetSummaryGroupsAsync))] = 1,

        // Tax buckets group lines by the resolved tax profile version, which needs the same CASE
        // over the profile history as the summary; tenantId is an explicit SQL parameter.
        [MethodKey(typeof(PnlReadStore), nameof(PnlReadStore.GetTaxBucketsAsync))] = 1,

        // Global maintenance scan looks for tenants without daily aggregates; it runs outside a
        // tenant scope by design and returns only TenantId with date bounds, no tenant data.
        [MethodKey(typeof(PnlAggregateStore), nameof(PnlAggregateStore.LoadTenantsMissingAggregatesAsync))] = 1,

        // Advisory lock takes no table data; the lock key is derived from the resolved tenant.
        [MethodKey(typeof(PnlAggregateStore), nameof(PnlAggregateStore.ReplaceRangeAsync))] = 1,
    };

    private static readonly string EfRelationalAssemblyName =
        typeof(RelationalQueryableExtensions).Assembly.GetName().Name!;

    private static readonly HashSet<string> EfRawSqlMethodNames = new(StringComparer.Ordinal)
    {
        "FromSql",
        "FromSqlRaw",
        "FromSqlInterpolated",
        "SqlQuery",
        "SqlQueryRaw",
        "ExecuteSql",
        "ExecuteSqlRaw",
        "ExecuteSqlRawAsync",
        "ExecuteSqlInterpolated",
        "ExecuteSqlInterpolatedAsync",
        "GetDbConnection",
    };

    [Fact]
    public void ProductionCode_UsesRawSqlOrDirectDatabaseAccessOnlyFromAllowlist()
    {
        // Arrange
        Dictionary<string, int> usages = ProductionIlScanner.CountCalls(IsRawSqlOrDirectDatabaseAccess);

        // Act
        string[] unexpected = usages.Keys
            .Where(key => !AllowedUsages.ContainsKey(key))
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToArray();

        // Assert
        usages.Should().NotBeEmpty("the scanner must find the known raw SQL calls");
        unexpected.Should().BeEmpty(
            "raw SQL and direct ADO.NET/Dapper access bypass the tenant query filter; add the method to the allowlist with a documented reason");
    }

    [Fact]
    public void Allowlist_MatchesScannedUsages()
    {
        // Arrange
        Dictionary<string, int> usages = ProductionIlScanner.CountCalls(IsRawSqlOrDirectDatabaseAccess);
        List<string> mismatches = new();

        // Act
        foreach (KeyValuePair<string, int> entry in AllowedUsages)
        {
            int actual = usages.TryGetValue(entry.Key, out int count) ? count : 0;

            if (actual != entry.Value)
            {
                mismatches.Add($"{entry.Key}: expected {entry.Value}, found {actual}");
            }
        }

        // Assert
        mismatches.Should().BeEmpty(
            "stale allowlist entries or extra raw SQL calls in an allowlisted method must be reconciled");
    }

    private static string MethodKey(Type type, string methodName)
    {
        return $"{type.FullName}.{methodName}";
    }

    private static bool IsRawSqlOrDirectDatabaseAccess(MethodBase method)
    {
        Type? declaringType = method.DeclaringType;

        if (declaringType == null)
        {
            return false;
        }

        if (IsEfRawSqlMethod(method))
        {
            return true;
        }

        if (IsDapperType(declaringType))
        {
            return true;
        }

        // DbTransaction is intentionally not blocked: GetDbTransaction() is used to inspect
        // transaction state, and SQL still has to go through DbCommand/DbBatch.
        if (typeof(DbConnection).IsAssignableFrom(declaringType)
            || typeof(DbCommand).IsAssignableFrom(declaringType)
            || typeof(DbDataReader).IsAssignableFrom(declaringType)
            || typeof(DbDataSource).IsAssignableFrom(declaringType)
            || typeof(DbBatch).IsAssignableFrom(declaringType)
            || typeof(DbProviderFactory).IsAssignableFrom(declaringType))
        {
            return true;
        }

        return declaringType == typeof(DbProviderFactories);
    }

    private static bool IsEfRawSqlMethod(MethodBase method)
    {
        if (method is not MethodInfo methodInfo)
        {
            return false;
        }

        MethodInfo definition = methodInfo.IsGenericMethod
            ? methodInfo.GetGenericMethodDefinition()
            : methodInfo;

        Type? declaringType = definition.DeclaringType;

        return declaringType != null
            && string.Equals(
                declaringType.Assembly.GetName().Name,
                EfRelationalAssemblyName,
                StringComparison.Ordinal)
            && EfRawSqlMethodNames.Contains(definition.Name);
    }

    private static bool IsDapperType(Type type)
    {
        string? assemblyName = type.Assembly.GetName().Name;

        return string.Equals(assemblyName, "Dapper", StringComparison.Ordinal)
            || (assemblyName != null && assemblyName.StartsWith("Dapper.", StringComparison.Ordinal));
    }
}
