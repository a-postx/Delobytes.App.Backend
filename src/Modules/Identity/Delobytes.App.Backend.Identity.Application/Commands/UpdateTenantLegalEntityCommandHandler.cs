using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Command to update tenant legal entity settings.
/// </summary>
public class UpdateTenantLegalEntityCommand : IRequest<UpdateTenantLegalEntityResponse>, IRequireRole
{
    public Guid TenantId { get; set; }

    public string? LegalName { get; set; }

    public string? Inn { get; set; }

    public string? Kpp { get; set; }

    public string? Ogrn { get; set; }

    public string? Ogrnip { get; set; }

    public string? LegalAddress { get; set; }

    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Administrator };
}

public class UpdateTenantLegalEntityResponse
{
    public Guid TenantId { get; set; }

    public string? LegalName { get; set; }

    public string? Inn { get; set; }

    public string? Kpp { get; set; }

    public string? Ogrn { get; set; }

    public string? Ogrnip { get; set; }

    public string? LegalAddress { get; set; }
}

public class UpdateTenantLegalEntityCommandHandler : IRequestHandler<UpdateTenantLegalEntityCommand, UpdateTenantLegalEntityResponse>
{
    private readonly ITenantRepository _tenantRepository;
    private readonly TimeProvider _timeProvider;

    public UpdateTenantLegalEntityCommandHandler(ITenantRepository tenantRepository, TimeProvider timeProvider)
    {
        _tenantRepository = tenantRepository;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<UpdateTenantLegalEntityResponse> Handle(UpdateTenantLegalEntityCommand request, CancellationToken cancellationToken)
    {
        Domain.Entities.Tenant? tenant = await _tenantRepository.FindByIdAsync(request.TenantId, cancellationToken) ?? throw new AppException(IdentityErrorCodes.TenantNotFound, $"Пространство с ID {request.TenantId} не найдено.");

        tenant.LegalName = request.LegalName;
        tenant.Inn = request.Inn;
        tenant.Kpp = request.Kpp;
        tenant.Ogrn = request.Ogrn;
        tenant.Ogrnip = request.Ogrnip;
        tenant.LegalAddress = request.LegalAddress;
        tenant.UpdatedAt = _timeProvider.GetUtcNow();

        _tenantRepository.Update(tenant);
        await _tenantRepository.SaveChangesAsync(cancellationToken);

        return new UpdateTenantLegalEntityResponse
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
