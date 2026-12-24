using Delobytes.App.Backend.Contracts.Interfaces;

namespace Delobytes.App.Backend.Postgres.Tests.Infrastructure;

/// <summary>
/// Fixed-value tenant context for tests that need a specific tenant or deliberately none.
/// </summary>
public sealed class TestTenantContext : ITenantContext
{
    public TestTenantContext(Guid? tenantId)
    {
        TenantId = tenantId;
    }

    public Guid? TenantId { get; }
}
