using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Command to accept an invitation to join a tenant.
/// </summary>
public class AcceptInvitationCommand : IRequest<AcceptInvitationResponse>
{
    /// <summary>
    /// Gets or sets the invitation token.
    /// </summary>
    public string Token { get; set; } = default!;

    /// <summary>
    /// Gets or sets the user identifier who is accepting the invitation.
    /// </summary>
    public Guid UserId { get; set; }
}

/// <summary>
/// Response returned by AcceptInvitationCommand.
/// </summary>
public class AcceptInvitationResponse
{
    /// <summary>
    /// Gets or sets the tenant identifier.
    /// </summary>
    public Guid TenantId { get; set; }

    /// <summary>
    /// Gets or sets the tenant name.
    /// </summary>
    public string TenantName { get; set; } = default!;

    /// <summary>
    /// Gets or sets the assigned role.
    /// </summary>
    public string Role { get; set; } = default!;

    /// <summary>
    /// Gets or sets the JWT access token with the new tenant context.
    /// </summary>
    public string AccessToken { get; set; } = default!;
}

/// <summary>
/// Handler for AcceptInvitationCommand.
/// </summary>
public class AcceptInvitationCommandHandler : IRequestHandler<AcceptInvitationCommand, AcceptInvitationResponse>
{
    private readonly IInvitationRepository _invitationRepository;
    private readonly ITenantMembershipRepository _membershipRepository;
    private readonly IUserRepository _userRepository;
    private readonly IJwtTokenService _jwtTokenService;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="AcceptInvitationCommandHandler"/> class.
    /// </summary>
    public AcceptInvitationCommandHandler(
        IInvitationRepository invitationRepository,
        ITenantMembershipRepository membershipRepository,
        IUserRepository userRepository,
        IJwtTokenService jwtTokenService,
        TimeProvider timeProvider)
    {
        _invitationRepository = invitationRepository;
        _membershipRepository = membershipRepository;
        _userRepository = userRepository;
        _jwtTokenService = jwtTokenService;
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

        TenantMembership membership = new TenantMembership
        {
            Id = EntityId.New(),
            UserId = request.UserId,
            TenantId = invitation.TenantId,
            Role = invitation.Role,
            CreatedAt = now,
            IsActive = true,
        };

        _membershipRepository.Add(membership);

        invitation.IsAccepted = true;
        invitation.AcceptedAt = now;
        invitation.AcceptedByUserId = request.UserId;

        await _membershipRepository.SaveChangesAsync(cancellationToken);

        string token = _jwtTokenService.GenerateToken(request.UserId, invitation.TenantId, invitation.Role);

        return new AcceptInvitationResponse
        {
            TenantId = invitation.TenantId,
            TenantName = invitation.Tenant.Name,
            Role = invitation.Role.ToString(),
            AccessToken = token,
        };
    }
}
