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
    private readonly IJwtTokenService _jwtTokenService;

    public SwitchTenantCommandHandler(
        ITenantMembershipRepository membershipRepository,
        IUserRepository userRepository,
        IJwtTokenService jwtTokenService)
    {
        _membershipRepository = membershipRepository;
        _userRepository = userRepository;
        _jwtTokenService = jwtTokenService;
    }

    /// <inheritdoc/>
    public async Task<SwitchTenantResponse> Handle(SwitchTenantCommand request, CancellationToken cancellationToken)
    {
        TenantMembership? membership = await _membershipRepository
            .FindActiveByUserAndTenantAsync(request.UserId, request.TargetTenantId, cancellationToken) ?? throw new AppException(IdentityErrorCodes.MembershipNotFound, "Пользователь не состоит в указанном пространстве.");

        User? user = await _userRepository.FindByIdAsync(request.UserId, cancellationToken);

        if (user != null)
        {
            user.LastActiveTenantId = request.TargetTenantId;
            await _userRepository.SaveChangesAsync(cancellationToken);
        }

        string token = _jwtTokenService.GenerateToken(request.UserId, request.TargetTenantId, membership.Role);

        return new SwitchTenantResponse
        {
            AccessToken = token,
        };
    }
}
