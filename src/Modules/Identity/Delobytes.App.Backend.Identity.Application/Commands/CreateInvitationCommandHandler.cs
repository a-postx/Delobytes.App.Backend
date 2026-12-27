using Delobytes.App.Backend.Billing.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Command to create an invitation to join a tenant.
/// </summary>
public class CreateInvitationCommand : IRequest<CreateInvitationResponse>, IRequireRole
{
    public Guid TenantId { get; set; }

    /// <summary>
    /// Gets or sets the email address of the invitee.
    /// </summary>
    public string Email { get; set; } = default!;

    /// <summary>
    /// Gets or sets the role that will be assigned upon acceptance.
    /// </summary>
    public Role Role { get; set; }

    public Guid InvitedByUserId { get; set; }

    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Administrator };
}

/// <summary>
/// Response returned by CreateInvitationCommand.
/// </summary>
public class CreateInvitationResponse
{
    public Guid InvitationId { get; set; }

    public string Token { get; set; } = default!;

    /// <summary>
    /// Gets or sets the email address of the invitee.
    /// </summary>
    public string Email { get; set; } = default!;

    /// <summary>
    /// Gets or sets the role that will be assigned.
    /// </summary>
    public string Role { get; set; } = default!;

    public DateTimeOffset ExpiresAt { get; set; }
}

public class CreateInvitationCommandHandler : IRequestHandler<CreateInvitationCommand, CreateInvitationResponse>
{
    private readonly IInvitationRepository _invitationRepository;
    private readonly ITenantMembershipRepository _membershipRepository;
    private readonly IUserRepository _userRepository;
    private readonly IIdentityTransactionFactory _transactionFactory;
    private readonly ITenantEntitlementsProvider _entitlementsProvider;
    private readonly TimeProvider _timeProvider;

    public CreateInvitationCommandHandler(
        IInvitationRepository invitationRepository,
        ITenantMembershipRepository membershipRepository,
        IUserRepository userRepository,
        IIdentityTransactionFactory transactionFactory,
        ITenantEntitlementsProvider entitlementsProvider,
        TimeProvider timeProvider)
    {
        _invitationRepository = invitationRepository;
        _membershipRepository = membershipRepository;
        _userRepository = userRepository;
        _transactionFactory = transactionFactory;
        _entitlementsProvider = entitlementsProvider;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<CreateInvitationResponse> Handle(CreateInvitationCommand request, CancellationToken cancellationToken)
    {
        TenantMembership? inviterMembership = await _membershipRepository
            .FindActiveByUserAndTenantAsync(request.InvitedByUserId, request.TenantId, cancellationToken);

        if (inviterMembership == null || inviterMembership.Role != Role.Administrator)
        {
            throw new AppException(ErrorCodes.Common.Forbidden);
        }

        User? existingUser = await _userRepository.FindByEmailAsync(request.Email, cancellationToken);

        if (existingUser != null)
        {
            TenantMembership? existingMembership = await _membershipRepository
                .FindActiveByUserAndTenantAsync(existingUser.Id, request.TenantId, cancellationToken);

            if (existingMembership != null)
            {
                throw new AppException(IdentityErrorCodes.AlreadyMember);
            }
        }

        Invitation? existingInvitation = await _invitationRepository
            .FindPendingByTenantAndEmailAsync(request.TenantId, request.Email, cancellationToken);

        if (existingInvitation != null)
        {
            throw new AppException(IdentityErrorCodes.InvitationAlreadyExists);
        }

        TenantEntitlements entitlements =
            await _entitlementsProvider.GetForTenantAsync(request.TenantId, cancellationToken);

        if (!entitlements.HasServiceAccess)
        {
            throw new AppException(BillingErrorCodes.SubscriptionInactive);
        }

        await using IIdentityTransaction transaction = await _transactionFactory.BeginAsync(cancellationToken);

        try
        {
            await _membershipRepository.LockSeatQuotaAsync(request.TenantId, cancellationToken);

            if (entitlements.MaxUsers.HasValue)
            {
                int activeUsers =
                    await _membershipRepository.CountActiveByTenantAsync(request.TenantId, cancellationToken);
                int pendingInvitations =
                    await _invitationRepository.CountPendingByTenantAsync(request.TenantId, cancellationToken);

                if (activeUsers + pendingInvitations >= entitlements.MaxUsers.Value)
                {
                    throw new AppException(IdentityErrorCodes.SeatLimitReached);
                }
            }

            string token = Guid.NewGuid().ToString();
            DateTimeOffset now = _timeProvider.GetUtcNow();

            Invitation invitation = new Invitation
            {
                Id = EntityId.New(),
                TenantId = request.TenantId,
                Email = request.Email,
                Role = request.Role,
                Token = token,
                ExpiresAt = now.AddDays(7),
                IsAccepted = false,
            };

            _invitationRepository.Add(invitation);
            await _invitationRepository.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return new CreateInvitationResponse
            {
                InvitationId = invitation.Id,
                Token = invitation.Token,
                Email = invitation.Email,
                Role = invitation.Role.ToString(),
                ExpiresAt = invitation.ExpiresAt,
            };
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }
}
