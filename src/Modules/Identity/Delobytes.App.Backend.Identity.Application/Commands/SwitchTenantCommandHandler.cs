using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Command to switch active tenant for a user.
/// </summary>
public class SwitchTenantCommand : IRequest<SwitchTenantResponse>
{
    public Guid UserId { get; set; }

    public Guid TargetTenantId { get; set; }

    /// <summary>
    /// Gets or sets the session receiving the new tenant context, when available.
    /// </summary>
    public Guid? SessionId { get; set; }
}

public class SwitchTenantResponse
{
    /// <summary>
    /// Gets or sets the new JWT access token with updated tenant context.
    /// </summary>
    public string AccessToken { get; set; } = default!;
}

public class SwitchTenantCommandHandler : IRequestHandler<SwitchTenantCommand, SwitchTenantResponse>
{
    private readonly ITenantMembershipRepository _membershipRepository;
    private readonly IUserRepository _userRepository;
    private readonly ISessionService _sessionService;
    private readonly IJwtTokenService _jwtTokenService;
    private readonly IIdentityTransactionFactory _transactionFactory;

    public SwitchTenantCommandHandler(
        ITenantMembershipRepository membershipRepository,
        IUserRepository userRepository,
        ISessionService sessionService,
        IJwtTokenService jwtTokenService,
        IIdentityTransactionFactory transactionFactory)
    {
        _membershipRepository = membershipRepository;
        _userRepository = userRepository;
        _sessionService = sessionService;
        _jwtTokenService = jwtTokenService;
        _transactionFactory = transactionFactory;
    }

    /// <inheritdoc/>
    public async Task<SwitchTenantResponse> Handle(SwitchTenantCommand request, CancellationToken cancellationToken)
    {
        TenantMembership? membership = await _membershipRepository
            .FindActiveByUserAndTenantAsync(request.UserId, request.TargetTenantId, cancellationToken) ?? throw new AppException(IdentityErrorCodes.MembershipNotFound, "Пользователь не состоит в указанном пространстве.");

        User? user = await _userRepository.FindByIdAsync(request.UserId, cancellationToken);

        await using IIdentityTransaction transaction = await _transactionFactory.BeginAsync(cancellationToken);
        try
        {
            if (user != null)
            {
                user.LastActiveTenantId = request.TargetTenantId;
                await _userRepository.SaveChangesAsync(cancellationToken);
            }

            if (request.SessionId.HasValue)
            {
                bool changed = await _sessionService.ChangeTenantAsync(
                    request.SessionId.Value,
                    request.UserId,
                    request.TargetTenantId,
                    cancellationToken);

                if (!changed)
                {
                    throw new AppException(IdentityErrorCodes.SessionInvalid);
                }
            }

            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }

        string token = request.SessionId.HasValue
            ? _jwtTokenService.GenerateToken(request.UserId, request.TargetTenantId, membership.Role, request.SessionId)
            : _jwtTokenService.GenerateToken(request.UserId, request.TargetTenantId, membership.Role);

        return new SwitchTenantResponse
        {
            AccessToken = token,
        };
    }
}
