using System.Reflection;
using Delobytes.App.Backend.Finance.Infrastructure.Persistence.Stores;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Integrations.Infrastructure.Persistence;
using Delobytes.App.Backend.Integrations.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Tests.ArchTests;

/// <summary>
/// Tenant isolation on the application side relies on the EF Core query filter registered by
/// TenantScopedDbContext. IgnoreQueryFilters() bypasses that filter, so every call in production
/// code must be deliberate and listed here with its reason; any new bypass fails the test run.
/// </summary>
public class IgnoreQueryFiltersAllowlistTests
{
    // Key: "Namespace.Type.Method", value: expected number of IgnoreQueryFilters() calls in the method.
    private static readonly Dictionary<string, int> AllowedUsages = new(StringComparer.Ordinal)
    {
        // System-level cross-tenant work: background sweeps, schedulers and reconcilers run
        // without an ambient tenant and must see every tenant's rows.
        [MethodKey(typeof(RawApiResponseRepository), nameof(RawApiResponseRepository.DeleteOlderThanAsync))] = 1,
        [MethodKey(typeof(ConnectionRepository), nameof(ConnectionRepository.GetStaleProvisioningAsync))] = 1,
        [MethodKey(typeof(JobScheduleRepository), nameof(JobScheduleRepository.GetDueSchedulesAsync))] = 1,
        [MethodKey(typeof(JobRunRepository), nameof(JobRunRepository.GetRunningJobsOlderThanAsync))] = 1,
        [MethodKey(typeof(JobRunRepository), nameof(JobRunRepository.GetPendingJobsOlderThanAsync))] = 1,
        [MethodKey(typeof(ConnectionSchedulesBackfill), nameof(ConnectionSchedulesBackfill.RunAsync))] = 1,
        [MethodKey(typeof(PnlExpectationStore), nameof(PnlExpectationStore.LoadTenantIdsWithDueAsync))] = 1,

        // Invitation acceptance: the accepting user is not yet a member of the target tenant,
        // and authorization comes from the secret token plus the email match, not tenant membership.
        [MethodKey(typeof(InvitationRepository), nameof(InvitationRepository.FindByTokenAsync))] = 1,
    };

    [Fact]
    public void ProductionCode_CallsIgnoreQueryFiltersOnlyFromAllowlist()
    {
        // Arrange
        Dictionary<string, int> usages = ProductionIlScanner.CountCalls(IsIgnoreQueryFilters);

        // Act
        string[] unexpected = usages.Keys
            .Where(key => !AllowedUsages.ContainsKey(key))
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToArray();

        // Assert
        usages.Should().NotBeEmpty("the scanner must find the known IgnoreQueryFilters calls");
        unexpected.Should().BeEmpty(
            "IgnoreQueryFilters bypasses the tenant query filter; add the method to the allowlist with a documented reason");
    }

    [Fact]
    public void Allowlist_MatchesScannedUsages()
    {
        // Arrange
        Dictionary<string, int> usages = ProductionIlScanner.CountCalls(IsIgnoreQueryFilters);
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
            "stale allowlist entries or extra IgnoreQueryFilters calls in an allowlisted method must be reconciled");
    }

    private static string MethodKey(Type type, string methodName)
    {
        return $"{type.FullName}.{methodName}";
    }

    private static bool IsIgnoreQueryFilters(MethodBase method)
    {
        if (method is not MethodInfo methodInfo)
        {
            return false;
        }

        MethodInfo definition = methodInfo.IsGenericMethod
            ? methodInfo.GetGenericMethodDefinition()
            : methodInfo;

        return definition.DeclaringType == typeof(EntityFrameworkQueryableExtensions)
            && string.Equals(
                definition.Name,
                nameof(EntityFrameworkQueryableExtensions.IgnoreQueryFilters),
                StringComparison.Ordinal);
    }
}
