using Delobytes.App.Backend.Identity.Domain.Constants;

namespace Delobytes.App.Backend.Identity.Domain.Entities;

/// <summary>
/// Represents a tenant (organization/workspace) in the multi-tenant system.
/// </summary>
public class Tenant
{
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the tenant name (required).
    /// </summary>
    public string Name { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public bool IsActive { get; set; }

    // ── Legal entity details ───────────────────────────────────────────────────

    /// <summary>Full legal name (e.g., ООО "Ромашка").</summary>
    public string? LegalName { get; set; }

    /// <summary>Taxpayer identification number (ИНН).</summary>
    public string? Inn { get; set; }

    /// <summary>Tax registration reason code (КПП).</summary>
    public string? Kpp { get; set; }

    /// <summary>Primary state registration number of an organization (ОГРН).</summary>
    public string? Ogrn { get; set; }

    /// <summary>State registration number of an individual entrepreneur (ОГРНИП).</summary>
    public string? Ogrnip { get; set; }

    public string? LegalAddress { get; set; }

    public int MaxBackgroundJobsParallelism { get; set; }

    // ── Business settings ──────────────────────────────────────────────────────

    /// <summary>Primary business currency (ISO 4217 code).</summary>
    public string Currency { get; set; } = TenantCurrencies.Rub;

    /// <summary>Timezone ID (e.g., "Europe/Moscow").</summary>
    public string TimeZone { get; set; } = "Europe/Moscow";

    public ICollection<TenantMembership> Memberships { get; set; } = new List<TenantMembership>();
}
