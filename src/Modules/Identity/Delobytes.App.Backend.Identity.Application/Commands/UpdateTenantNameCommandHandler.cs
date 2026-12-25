using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Commands;

public class UpdateTenantNameCommand : IRequest<UpdateTenantNameResponse>, IRequireRole
{
    public Guid TenantId { get; set; }

    public string Name { get; set; } = default!;

    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Administrator };
}

public class UpdateTenantNameResponse
{
    public Guid TenantId { get; set; }

    public string Name { get; set; } = default!;
}

public class UpdateTenantNameCommandHandler : IRequestHandler<UpdateTenantNameCommand, UpdateTenantNameResponse>
{
    private readonly ITenantRepository _tenantRepository;
    private readonly TimeProvider _timeProvider;

    public UpdateTenantNameCommandHandler(ITenantRepository tenantRepository, TimeProvider timeProvider)
    {
        _tenantRepository = tenantRepository;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<UpdateTenantNameResponse> Handle(UpdateTenantNameCommand request, CancellationToken cancellationToken)
    {
        Domain.Entities.Tenant? tenant = await _tenantRepository.FindByIdAsync(request.TenantId, cancellationToken) ?? throw new AppException(IdentityErrorCodes.TenantNotFound, $"Пространство с ID {request.TenantId} не найдено.");

        tenant.Name = request.Name;
        tenant.UpdatedAt = _timeProvider.GetUtcNow();

        _tenantRepository.Update(tenant);
        await _tenantRepository.SaveChangesAsync(cancellationToken);

        return new UpdateTenantNameResponse
        {
            TenantId = tenant.Id,
            Name = tenant.Name,
        };
    }
}
