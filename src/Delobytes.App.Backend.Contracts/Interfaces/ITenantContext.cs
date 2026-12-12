namespace Delobytes.App.Backend.Contracts.Interfaces;

/// <summary>
/// Provides access to the current tenant context.
/// </summary>
public interface ITenantContext
{
    /// <summary>
    /// Gets the current tenant identifier from JWT token claims or event bus message.
    /// </summary>
    public Guid? TenantId { get; }
}
