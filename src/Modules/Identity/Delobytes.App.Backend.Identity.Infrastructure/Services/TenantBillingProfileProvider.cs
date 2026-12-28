using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;

namespace Delobytes.App.Backend.Identity.Infrastructure.Services;

/// <summary>
/// Provides legal entity details of a tenant for billing documents.
/// </summary>
public class TenantBillingProfileProvider : ITenantBillingProfileProvider
{
    private readonly ITenantRepository _tenantRepository;

    public TenantBillingProfileProvider(ITenantRepository tenantRepository)
    {
        _tenantRepository = tenantRepository;
    }

    /// <inheritdoc/>
    public async Task<TenantBillingProfile?> GetAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        Tenant? tenant = await _tenantRepository.FindByIdAsync(tenantId, cancellationToken);

        if (tenant is null)
        {
            return null;
        }

        return new TenantBillingProfile
        {
            LegalName = tenant.LegalName,
            Inn = tenant.Inn,
            Kpp = tenant.Kpp,
            Ogrn = tenant.Ogrn,
            Ogrnip = tenant.Ogrnip,
            LegalAddress = tenant.LegalAddress,
        };
    }
}
