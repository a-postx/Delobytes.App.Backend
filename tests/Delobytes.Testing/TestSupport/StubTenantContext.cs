using System;
using Delobytes.App.Backend.Contracts.Interfaces;

namespace Delobytes.Testing;

/// <summary>
/// Tenant context double with a fixed identifier. Tests that only need a tenant to satisfy a
/// constructor use it instead of rebuilding the same ITenantContext mock.
/// </summary>
public sealed class StubTenantContext : ITenantContext
{
    public Guid? TenantId { get; set; } = Guid.Parse("22222222-2222-2222-2222-222222222222");
}
