using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Queries.TaxProfiles;

/// <summary>
/// Запрос списка версий налогового профиля тенанта.
/// </summary>
public class GetTenantTaxProfilesQuery : IRequest<GetTenantTaxProfilesResponse>
{
    public Guid TenantId { get; set; }
}

/// <summary>
/// Ответ на запрос списка налоговых профилей тенанта.
/// </summary>
public class GetTenantTaxProfilesResponse
{
    /// <summary>
    /// Gets or sets версии профиля, отсортированные по дате начала по убыванию.
    /// </summary>
    public List<TenantTaxProfileItem> Items { get; set; } = new List<TenantTaxProfileItem>();

    /// <summary>
    /// Gets or sets the version effective today in the tenant's time zone, or null when every
    /// version starts in the future. The client shows its «Текущий» badge from this value instead
    /// of deriving the profile from the list.
    /// </summary>
    public Guid? ActiveId { get; set; }

    /// <summary>
    /// Gets or sets the last assigned version: the one with the greatest <c>ValidFrom</c>,
    /// regardless of whether it has already taken effect.
    /// </summary>
    public Guid? LatestId { get; set; }

    /// <summary>
    /// Gets or sets the earliest date a new version may start: one day after the latest version.
    /// Null when the tenant has no versions; the create rule rejects anything not later than the
    /// latest version, so the client must not compute this bound itself.
    /// </summary>
    public DateOnly? NextValidFrom { get; set; }

    /// <summary>
    /// Gets or sets the version the delete endpoint accepts right now: the latest one, and only
    /// while it has not taken effect. Null when nothing is deletable. Both delete rules (latest,
    /// not yet effective) are enforced by the command handler; the list only mirrors its decision.
    /// </summary>
    public Guid? DeletableId { get; set; }
}

/// <summary>
/// Версия налогового профиля в списке.
/// </summary>
public class TenantTaxProfileItem
{
    public Guid Id { get; set; }

    public TaxRegime Regime { get; set; }

    public decimal RatePercent { get; set; }

    public VatType Vat { get; set; }

    public DateOnly ValidFrom { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedByUserId { get; set; }
}

public class GetTenantTaxProfilesQueryHandler : IRequestHandler<GetTenantTaxProfilesQuery, GetTenantTaxProfilesResponse>
{
    private readonly ITenantTaxProfileRepository _taxProfileRepository;
    private readonly ITenantTimeService _tenantTimeService;

    public GetTenantTaxProfilesQueryHandler(
        ITenantTaxProfileRepository taxProfileRepository,
        ITenantTimeService tenantTimeService)
    {
        _taxProfileRepository = taxProfileRepository;
        _tenantTimeService = tenantTimeService;
    }

    /// <inheritdoc/>
    public async Task<GetTenantTaxProfilesResponse> Handle(
        GetTenantTaxProfilesQuery request,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<TenantTaxProfile> profiles = await _taxProfileRepository.GetByTenantAsync(request.TenantId, cancellationToken);

        // The tenant's calendar date, not UTC: a rate effective 00:30 Moscow time on the 1st would
        // otherwise count as tomorrow's for the whole previous UTC day.
        DateOnly tenantToday = await _tenantTimeService.GetTodayAsync(cancellationToken);

        TenantTaxProfile? latest = profiles.MaxBy(profile => profile.ValidFrom);
        TenantTaxProfile? active = profiles
            .Where(profile => profile.ValidFrom <= tenantToday)
            .MaxBy(profile => profile.ValidFrom);

        return new GetTenantTaxProfilesResponse
        {
            // Newest first: the list is the display order, so the client does not sort it.
            Items = profiles
                .OrderByDescending(profile => profile.ValidFrom)
                .Select(profile => new TenantTaxProfileItem
                {
                    Id = profile.Id,
                    Regime = profile.Regime,
                    RatePercent = profile.RatePercent,
                    Vat = profile.Vat,
                    ValidFrom = profile.ValidFrom,
                    CreatedAt = profile.CreatedAt,
                    CreatedByUserId = profile.CreatedByUserId,
                })
                .ToList(),

            ActiveId = active?.Id,
            LatestId = latest?.Id,
            NextValidFrom = latest == null ? null : latest.ValidFrom.AddDays(1),
            DeletableId = latest != null && latest.ValidFrom > tenantToday ? latest.Id : null,
        };
    }
}
