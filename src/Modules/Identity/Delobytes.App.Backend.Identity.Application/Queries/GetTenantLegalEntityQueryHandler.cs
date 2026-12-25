using Delobytes.App.Backend.Contracts.Errors;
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

    /// <summary>
    /// Gets or sets the full legal name.
    /// </summary>
    public string? LegalName { get; set; }

    /// <summary>
    /// Gets or sets the taxpayer identification number (ИНН).
    /// </summary>
    public string? Inn { get; set; }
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
        };
    }
}
