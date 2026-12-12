using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;

namespace Delobytes.App.Backend.Identity.Infrastructure.Services;

/// <summary>
/// Провайдер настроек тенанта для других модулей.
/// </summary>
public class TenantSettingsProvider : ITenantSettingsProvider
{
    private readonly ITenantRepository _tenantRepository;
    private readonly ITenantTaxProfileRepository _taxProfileRepository;
    private readonly ITenantContext _tenantContext;

    /// <summary>
    /// Initializes a new instance of the <see cref="TenantSettingsProvider"/> class.
    /// </summary>
    /// <param name="tenantRepository">Хранилище тенантов.</param>
    /// <param name="taxProfileRepository">Хранилище версий налогового профиля.</param>
    /// <param name="tenantContext">Контекст текущего тенанта.</param>
    public TenantSettingsProvider(
        ITenantRepository tenantRepository,
        ITenantTaxProfileRepository taxProfileRepository,
        ITenantContext tenantContext)
    {
        _tenantRepository = tenantRepository;
        _taxProfileRepository = taxProfileRepository;
        _tenantContext = tenantContext;
    }

    /// <inheritdoc/>
    public async Task<TenantAccountingSettings> GetAccountingSettingsAsync(CancellationToken cancellationToken)
    {
        Tenant tenant = await FindCurrentTenantAsync(cancellationToken);

        return new TenantAccountingSettings
        {
            Currency = tenant.Currency,
            TimeZoneId = tenant.TimeZone,
        };
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<TenantTaxProfileSnapshot>> GetTaxProfileHistoryAsync(CancellationToken cancellationToken)
    {
        Guid tenantId = ResolveTenantId();

        IReadOnlyList<TenantTaxProfile> profiles =
            await _taxProfileRepository.GetByTenantAsync(tenantId, cancellationToken);

        // Reporter reads walk this list in date order and resolve a profile by binary search, so the
        // repository's newest-first order is reversed here rather than at every call site.
        return profiles
            .OrderBy(profile => profile.ValidFrom)
            .Select(profile => new TenantTaxProfileSnapshot
            {
                Regime = profile.Regime,
                RatePercent = profile.RatePercent,
                Vat = profile.Vat,
                ValidFrom = profile.ValidFrom,
            })
            .ToList();
    }

    /// <inheritdoc/>
    public async Task<int> GetMaxBackgroundJobsParallelismAsync(CancellationToken cancellationToken)
    {
        Tenant tenant = await FindCurrentTenantAsync(cancellationToken);

        return tenant.MaxBackgroundJobsParallelism;
    }

    private Guid ResolveTenantId()
    {
        return _tenantContext.TenantId
            ?? throw new UnauthorizedAccessException("Пользователь не аутентифицирован.");
    }

    private async Task<Tenant> FindCurrentTenantAsync(CancellationToken cancellationToken)
    {
        Guid tenantId = ResolveTenantId();

        return await _tenantRepository.FindByIdAsync(tenantId, cancellationToken) ?? throw new AppException(IdentityErrorCodes.TenantNotFound, $"Пространство с ID {tenantId} не найдено.");
    }
}
