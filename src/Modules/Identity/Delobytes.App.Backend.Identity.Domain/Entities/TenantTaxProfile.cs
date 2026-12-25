using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Interfaces;

namespace Delobytes.App.Backend.Identity.Domain.Entities;

/// <summary>
/// Версия налогового профиля тенанта. Записи неизменяемы: изменение оформляется
/// новой версией с более поздним <see cref="ValidFrom"/>, чтобы прошлые периоды
/// оставались воспроизводимыми.
/// </summary>
public class TenantTaxProfile : ITenantScoped
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public TaxRegime Regime { get; set; }

    /// <summary>
    /// Gets or sets ставка налога в процентах (0–100), не доля.
    /// </summary>
    public decimal RatePercent { get; set; }

    public VatType Vat { get; set; }

    /// <summary>
    /// Gets or sets дата, с которой действует эта версия профиля.
    /// </summary>
    public DateOnly ValidFrom { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedByUserId { get; set; }
}
