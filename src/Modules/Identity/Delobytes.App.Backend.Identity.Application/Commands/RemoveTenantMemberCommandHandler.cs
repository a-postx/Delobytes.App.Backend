using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Commands;

public class RemoveTenantMemberCommand : IRequest<RemoveTenantMemberResponse>, IRequireRole
{
    public Guid TenantId { get; set; }

    public Guid TargetUserId { get; set; }

    /// <summary>
    /// Gets or sets the user identifier who is performing the removal.
    /// </summary>
    public Guid RemovedByUserId { get; set; }

    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Administrator };
}

/// <summary>
/// Response returned by RemoveTenantMemberCommand.
/// </summary>
public class RemoveTenantMemberResponse
{
    public bool Success { get; set; }
}

public class RemoveTenantMemberCommandHandler : IRequestHandler<RemoveTenantMemberCommand, RemoveTenantMemberResponse>
{
    private readonly ITenantMembershipRepository _membershipRepository;
    private readonly IUserAuthorizationCache _authorizationCache;
    private readonly ISessionService _sessionService;

    public RemoveTenantMemberCommandHandler(
        ITenantMembershipRepository membershipRepository,
        IUserAuthorizationCache authorizationCache,
        ISessionService sessionService)
    {
        _membershipRepository = membershipRepository;
        _authorizationCache = authorizationCache;
        _sessionService = sessionService;
    }

    /// <inheritdoc/>
    public async Task<RemoveTenantMemberResponse> Handle(RemoveTenantMemberCommand request, CancellationToken cancellationToken)
    {
        TenantMembership? removerMembership = await _membershipRepository
            .FindActiveByUserAndTenantAsync(request.RemovedByUserId, request.TenantId, cancellationToken);

        if (removerMembership == null || removerMembership.Role != Role.Administrator)
        {
            throw new AppException(ErrorCodes.Common.Forbidden);
        }

        TenantMembership? targetMembership = await _membershipRepository
            .FindActiveByUserAndTenantAsync(request.TargetUserId, request.TenantId, cancellationToken) ?? throw new AppException(IdentityErrorCodes.MembershipNotFound);

        if (targetMembership.Role == Role.Administrator)
        {
            int administratorCount = await _membershipRepository.CountAdministratorsByTenantAsync(request.TenantId, cancellationToken);

            if (administratorCount <= 1)
            {
                throw new AppException(IdentityErrorCodes.LastAdministratorProtected);
            }
        }

        _membershipRepository.Remove(targetMembership);
        await _membershipRepository.SaveChangesAsync(cancellationToken);
        _authorizationCache.Invalidate(targetMembership.UserId, targetMembership.TenantId);
        await _sessionService.RevokeAllForUserTenantAsync(
            targetMembership.UserId,
            targetMembership.TenantId,
            "membership_removed",
            cancellationToken);

        return new RemoveTenantMemberResponse
        {
            Success = true,
        };
    }
}
