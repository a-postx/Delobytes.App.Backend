using Delobytes.App.Backend.Billing.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Command to accept an invitation to join a tenant.
/// </summary>
public class AcceptInvitationCommand : IRequest<AcceptInvitationResponse>
{
    public string Token { get; set; } = default!;

    /// <summary>
    /// Gets or sets the user identifier who is accepting the invitation.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the session receiving the new tenant context, when available.
    /// </summary>
    public Guid? SessionId { get; set; }
}

/// <summary>
/// Response returned by AcceptInvitationCommand.
/// </summary>
public class AcceptInvitationResponse
{
    public Guid TenantId { get; set; }

    public string TenantName { get; set; } = default!;

    public string Role { get; set; } = default!;

    /// <summary>
    /// Gets or sets the JWT access token with the new tenant context.
    /// </summary>
    public string AccessToken { get; set; } = default!;
}

public class AcceptInvitationCommandHandler : IRequestHandler<AcceptInvitationCommand, AcceptInvitationResponse>
{
    private readonly IInvitationRepository _invitationRepository;
    private readonly ITenantMembershipRepository _membershipRepository;
    private readonly IUserRepository _userRepository;
    private readonly ISessionService _sessionService;
    private readonly IJwtTokenService _jwtTokenService;
    private readonly IUserAuthorizationCache _authorizationCache;
    private readonly IIdentityTransactionFactory _transactionFactory;
    private readonly ITenantEntitlementsProvider _entitlementsProvider;
    private readonly TimeProvider _timeProvider;

    public AcceptInvitationCommandHandler(
        IInvitationRepository invitationRepository,
        ITenantMembershipRepository membershipRepository,
        IUserRepository userRepository,
        ISessionService sessionService,
        IJwtTokenService jwtTokenService,
        IUserAuthorizationCache authorizationCache,
        IIdentityTransactionFactory transactionFactory,
        ITenantEntitlementsProvider entitlementsProvider,
        TimeProvider timeProvider)
    {
        _invitationRepository = invitationRepository;
        _membershipRepository = membershipRepository;
        _userRepository = userRepository;
        _sessionService = sessionService;
        _jwtTokenService = jwtTokenService;
        _authorizationCache = authorizationCache;
        _transactionFactory = transactionFactory;
        _entitlementsProvider = entitlementsProvider;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<AcceptInvitationResponse> Handle(AcceptInvitationCommand request, CancellationToken cancellationToken)
    {
        Invitation? invitation = await _invitationRepository.FindByTokenAsync(request.Token, cancellationToken) ?? throw new AppException(IdentityErrorCodes.InvitationNotFound);

        if (invitation.IsAccepted)
        {
            throw new AppException(IdentityErrorCodes.InvitationAlreadyAccepted);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (invitation.ExpiresAt < now)
        {
            throw new AppException(IdentityErrorCodes.InvitationExpired);
        }

        if (invitation.Tenant is null || !invitation.Tenant.IsActive)
        {
            throw new AppException(IdentityErrorCodes.TenantNotFound);
        }

        User? user = await _userRepository.FindByIdAsync(request.UserId, cancellationToken) ?? throw new AppException(IdentityErrorCodes.UserNotFound);

        if (!user.HasEmail(invitation.Email))
        {
            throw new AppException(IdentityErrorCodes.InvitationEmailMismatch);
        }

        // A typed address is not proof of ownership: without this gate anyone could register a
        // victim's address, open the invitation sent to it, and take the seat in a tenant they
        // do not own. Confirming the mailbox is the only thing that makes the address the user's.
        if (!user.EmailConfirmed)
        {
            throw new AppException(IdentityErrorCodes.EmailConfirmationRequired);
        }

        TenantMembership? existingMembership = await _membershipRepository
            .FindActiveByUserAndTenantAsync(request.UserId, invitation.TenantId, cancellationToken);

        if (existingMembership != null)
        {
            throw new AppException(IdentityErrorCodes.AlreadyMember);
        }

        TenantEntitlements entitlements =
            await _entitlementsProvider.GetForTenantAsync(invitation.TenantId, cancellationToken);

        if (!entitlements.HasServiceAccess)
        {
            throw new AppException(BillingErrorCodes.SubscriptionInactive);
        }

        TenantMembership membership = new TenantMembership
        {
            Id = EntityId.New(),
            UserId = request.UserId,
            TenantId = invitation.TenantId,
            Role = invitation.Role,
            CreatedAt = now,
            IsActive = true,
        };

        await using IIdentityTransaction transaction = await _transactionFactory.BeginAsync(cancellationToken);
        try
        {
            await _membershipRepository.LockSeatQuotaAsync(invitation.TenantId, cancellationToken);

            if (entitlements.MaxUsers.HasValue)
            {
                int activeUsers =
                    await _membershipRepository.CountActiveByTenantAsync(invitation.TenantId, cancellationToken);

                if (activeUsers >= entitlements.MaxUsers.Value)
                {
                    throw new AppException(IdentityErrorCodes.SeatLimitReached);
                }
            }

            _membershipRepository.Add(membership);

            invitation.IsAccepted = true;
            invitation.AcceptedAt = now;
            invitation.AcceptedByUserId = request.UserId;

            await _membershipRepository.SaveChangesAsync(cancellationToken);

            if (request.SessionId.HasValue)
            {
                bool changed = await _sessionService.ChangeTenantAsync(
                    request.SessionId.Value,
                    request.UserId,
                    invitation.TenantId,
                    cancellationToken);

                if (!changed)
                {
                    throw new AppException(IdentityErrorCodes.SessionInvalid);
                }
            }

            await transaction.CommitAsync(cancellationToken);
            _authorizationCache.Invalidate(request.UserId, invitation.TenantId);

            string token = request.SessionId.HasValue
                ? _jwtTokenService.GenerateToken(request.UserId, invitation.TenantId, invitation.Role, request.SessionId)
                : _jwtTokenService.GenerateToken(request.UserId, invitation.TenantId, invitation.Role);

            return new AcceptInvitationResponse
            {
                TenantId = invitation.TenantId,
                TenantName = invitation.Tenant.Name,
                Role = invitation.Role.ToString(),
                AccessToken = token,
            };
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }
}
