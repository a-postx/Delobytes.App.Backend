using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Queries.TaxProfiles;

/// <summary>
/// Запрос действующего на указанный момент налогового профиля тенанта.
/// </summary>
public class GetActiveTenantTaxProfileQuery : IRequest<GetActiveTenantTaxProfileResponse>
{
    public Guid TenantId { get; set; }

    /// <summary>
    /// Gets or sets момент времени; по умолчанию — текущий.
    /// </summary>
    public DateTimeOffset? At { get; set; }
}

/// <summary>
/// Ответ на запрос действующего налогового профиля.
/// </summary>
public class GetActiveTenantTaxProfileResponse
{
    /// <summary>
    /// Gets or sets признак наличия профиля на указанный момент.
    /// </summary>
    public bool Found { get; set; }

    public Guid Id { get; set; }

    public TaxRegime Regime { get; set; }

    public decimal RatePercent { get; set; }

    public VatType Vat { get; set; }

    public DateOnly ValidFrom { get; set; }
}

public class GetActiveTenantTaxProfileQueryHandler : IRequestHandler<GetActiveTenantTaxProfileQuery, GetActiveTenantTaxProfileResponse>
{
    private readonly ITenantTaxProfileRepository _taxProfileRepository;
    private readonly ITenantRepository _tenantRepository;
    private readonly TimeProvider _timeProvider;

    public GetActiveTenantTaxProfileQueryHandler(
        ITenantTaxProfileRepository taxProfileRepository,
        ITenantRepository tenantRepository,
        TimeProvider timeProvider)
    {
        _taxProfileRepository = taxProfileRepository;
        _tenantRepository = tenantRepository;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<GetActiveTenantTaxProfileResponse> Handle(
        GetActiveTenantTaxProfileQuery request,
        CancellationToken cancellationToken)
    {
        Tenant? tenant = await _tenantRepository.FindByIdAsync(request.TenantId, cancellationToken) ?? throw new AppException(IdentityErrorCodes.TenantNotFound, $"Пространство с ID {request.TenantId} не найдено.");

        // Дата берётся в часовом поясе тенанта, а не по UTC: заказ, сделанный в 00:30 по
        // Москве 1 января, приходит как 21:30 UTC 31 декабря и должен получить профиль
        // нового года, а не предыдущего.
        DateTimeOffset moment = request.At ?? _timeProvider.GetUtcNow();
        DateOnly date = TenantTimeZones.DateAt(moment, TenantTimeZones.Resolve(tenant.TimeZone));

        TenantTaxProfile? profile = await _taxProfileRepository.GetAtDateAsync(request.TenantId, date, cancellationToken);

        // Отсутствие налоговой настройки — нормальное состояние нового тенанта,
        // поэтому это не ошибка, а Found = false.
        if (profile == null)
        {
            return new GetActiveTenantTaxProfileResponse { Found = false };
        }

        return new GetActiveTenantTaxProfileResponse
        {
            Found = true,
            Id = profile.Id,
            Regime = profile.Regime,
            RatePercent = profile.RatePercent,
            Vat = profile.Vat,
            ValidFrom = profile.ValidFrom,
        };
    }
}
