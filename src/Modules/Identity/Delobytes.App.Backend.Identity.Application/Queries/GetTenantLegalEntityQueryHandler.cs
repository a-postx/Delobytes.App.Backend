using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Queries;

/// <summary>
/// Query to retrieve tenant legal entity settings.
/// </summary>
public class GetTenantLegalEntityQuery : IRequest<GetTenantLegalEntityResponse>
{
    public Guid TenantId { get; set; }
}

public class GetTenantLegalEntityResponse
{
    public Guid TenantId { get; set; }

    public string? LegalName { get; set; }

    public string? Inn { get; set; }

    public string? Kpp { get; set; }

    public string? Ogrn { get; set; }

    public string? Ogrnip { get; set; }

    public string? LegalAddress { get; set; }
}

public class GetTenantLegalEntityQueryHandler : IRequestHandler<GetTenantLegalEntityQuery, GetTenantLegalEntityResponse>
{
    private readonly ITenantRepository _tenantRepository;

    public GetTenantLegalEntityQueryHandler(ITenantRepository tenantRepository)
    {
        _tenantRepository = tenantRepository;
    }

    /// <inheritdoc/>
    public async Task<GetTenantLegalEntityResponse> Handle(GetTenantLegalEntityQuery request, CancellationToken cancellationToken)
    {
        Domain.Entities.Tenant? tenant = await _tenantRepository.FindByIdAsync(request.TenantId, cancellationToken) ?? throw new AppException(IdentityErrorCodes.TenantNotFound, $"Пространство с ID {request.TenantId} не найдено.");

        return new GetTenantLegalEntityResponse
        {
            TenantId = tenant.Id,
            LegalName = tenant.LegalName,
            Inn = tenant.Inn,
            Kpp = tenant.Kpp,
            Ogrn = tenant.Ogrn,
            Ogrnip = tenant.Ogrnip,
            LegalAddress = tenant.LegalAddress,
        };
    }
}
