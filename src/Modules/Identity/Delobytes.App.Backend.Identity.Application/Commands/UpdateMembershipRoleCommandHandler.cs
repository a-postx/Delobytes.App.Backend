using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Command to update a user's role within a tenant.
/// </summary>
public class UpdateMembershipRoleCommand : IRequest<UpdateMembershipRoleResponse>, IRequireRole
{
    public Guid TenantId { get; set; }

    public Guid TargetUserId { get; set; }

    public Role NewRole { get; set; }

    /// <summary>
    /// Gets or sets the user identifier who is performing the update.
    /// </summary>
    public Guid UpdatedByUserId { get; set; }

    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Administrator };
}

/// <summary>
/// Response returned by UpdateMembershipRoleCommand.
/// </summary>
public class UpdateMembershipRoleResponse
{
    public Guid MembershipId { get; set; }

    public Guid UserId { get; set; }

    public string Role { get; set; } = default!;
}

public class UpdateMembershipRoleCommandHandler : IRequestHandler<UpdateMembershipRoleCommand, UpdateMembershipRoleResponse>
{
    private readonly ITenantMembershipRepository _membershipRepository;
    private readonly IUserAuthorizationCache _authorizationCache;

    public UpdateMembershipRoleCommandHandler(
        ITenantMembershipRepository membershipRepository,
        IUserAuthorizationCache authorizationCache)
    {
        _membershipRepository = membershipRepository;
        _authorizationCache = authorizationCache;
    }

    /// <inheritdoc/>
    public async Task<UpdateMembershipRoleResponse> Handle(UpdateMembershipRoleCommand request, CancellationToken cancellationToken)
    {
        TenantMembership? updaterMembership = await _membershipRepository
            .FindActiveByUserAndTenantAsync(request.UpdatedByUserId, request.TenantId, cancellationToken);

        if (updaterMembership == null || updaterMembership.Role != Role.Administrator)
        {
            throw new AppException(ErrorCodes.Common.Forbidden);
        }

        TenantMembership? targetMembership = await _membershipRepository
            .FindActiveByUserAndTenantAsync(request.TargetUserId, request.TenantId, cancellationToken) ?? throw new AppException(IdentityErrorCodes.MembershipNotFound);

        if (targetMembership.Role == Role.Administrator && request.NewRole != Role.Administrator)
        {
            int administratorCount = await _membershipRepository.CountAdministratorsByTenantAsync(request.TenantId, cancellationToken);

            if (administratorCount <= 1)
            {
                throw new AppException(IdentityErrorCodes.LastAdministratorProtected);
            }
        }

        targetMembership.Role = request.NewRole;

        await _membershipRepository.SaveChangesAsync(cancellationToken);
        _authorizationCache.Invalidate(targetMembership.UserId, targetMembership.TenantId);

        return new UpdateMembershipRoleResponse
        {
            MembershipId = targetMembership.Id,
            UserId = targetMembership.UserId,
            Role = targetMembership.Role.ToString(),
        };
    }
}
