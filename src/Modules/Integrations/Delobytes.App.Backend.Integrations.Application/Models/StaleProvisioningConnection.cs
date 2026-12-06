using Delobytes.App.Backend.Integrations.Domain.Entities;

namespace Delobytes.App.Backend.Integrations.Application.Models;

/// <summary>
/// A connection stuck in <c>Provisioning</c>, with the tenant it belongs to.
/// </summary>
/// <remarks>
/// The tenant is carried explicitly because the reconciler reads across tenants: the query bypasses
/// the tenant filter, and each row has to be republished under its own tenant header.
/// </remarks>
public sealed class StaleProvisioningConnection
{
    public Guid TenantId { get; init; }

    public Connection Connection { get; init; } = default!;

    public string TemplateCode { get; init; } = default!;
}
