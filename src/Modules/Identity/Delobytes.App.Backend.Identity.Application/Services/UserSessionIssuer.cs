using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Domain.Entities;

namespace Delobytes.App.Backend.Identity.Application.Services;

/// <summary>
/// Default session issuer: resolves the active tenant membership, records the login,
/// creates the refresh-token session and signs a short-lived JWT for that session.
/// </summary>
public class UserSessionIssuer : IUserSessionIssuer
{
    private readonly IUserRepository _userRepository;
    private readonly ITenantMembershipRepository _membershipRepository;
    private readonly IJwtTokenService _jwtTokenService;
    private readonly ISessionService _sessionService;
    private readonly TimeProvider _timeProvider;

    public UserSessionIssuer(
        IUserRepository userRepository,
        ITenantMembershipRepository membershipRepository,
        IJwtTokenService jwtTokenService,
        ISessionService sessionService,
        TimeProvider timeProvider)
    {
        _userRepository = userRepository;
        _membershipRepository = membershipRepository;
        _jwtTokenService = jwtTokenService;
        _sessionService = sessionService;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<LoginResponse> IssueAsync(User user, CancellationToken cancellationToken)
    {
        IReadOnlyList<TenantMembership> memberships = await _membershipRepository
            .GetActiveByUserAsync(user.Id, cancellationToken);

        user.LastLoginAt = _timeProvider.GetUtcNow();

        TenantMembership? activeMembership = user.FindDefaultMembership(memberships);

        if (activeMembership is null)
        {
            // No tenant yet: the token carries the user only, so the client can create one.
            IssuedSession session = await _sessionService.CreateAsync(user.Id, null, cancellationToken);
            string setupToken = _jwtTokenService.GenerateToken(user.Id, null, null, session.SessionId);

            return new LoginResponse
            {
                UserId = user.Id,
                TenantId = null,
                RequiresTenantSetup = true,
                AccessToken = setupToken,
                RefreshToken = session.RefreshToken,
                RefreshTokenExpiresAt = session.RefreshExpiresAt,
                SessionId = session.SessionId,
            };
        }

        user.LastActiveTenantId = activeMembership.TenantId;

        IssuedSession issuedSession = await _sessionService.CreateAsync(
            user.Id,
            activeMembership.TenantId,
            cancellationToken);

        string token = _jwtTokenService.GenerateToken(
            user.Id,
            activeMembership.TenantId,
            activeMembership.Role,
            issuedSession.SessionId);

        return new LoginResponse
        {
            AccessToken = token,
            UserId = user.Id,
            TenantId = activeMembership.TenantId,
            RequiresTenantSetup = false,
            RefreshToken = issuedSession.RefreshToken,
            RefreshTokenExpiresAt = issuedSession.RefreshExpiresAt,
            SessionId = issuedSession.SessionId,
        };
    }

    /// <inheritdoc/>
    public async Task<LoginResponse> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        SessionRotationResult result = await _sessionService.RotateAsync(refreshToken, cancellationToken);

        if (result.Status == SessionRotationStatus.ConcurrentRefresh)
        {
            throw new AppException(IdentityErrorCodes.SessionRefreshConflict);
        }

        if (result.Status != SessionRotationStatus.Rotated || result.Session is null)
        {
            throw new AppException(IdentityErrorCodes.SessionInvalid);
        }

        RotatedSession rotated = result.Session;

        string accessToken = _jwtTokenService.GenerateToken(
            rotated.UserId,
            rotated.TenantId,
            rotated.Role,
            rotated.SessionId);

        return new LoginResponse
        {
            AccessToken = accessToken,
            UserId = rotated.UserId,
            TenantId = rotated.TenantId,
            RequiresTenantSetup = !rotated.TenantId.HasValue,
            RefreshToken = rotated.RefreshToken,
            RefreshTokenExpiresAt = rotated.RefreshExpiresAt,
            SessionId = rotated.SessionId,
        };
    }
}
