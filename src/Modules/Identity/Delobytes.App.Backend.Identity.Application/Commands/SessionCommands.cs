using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Rotates the refresh token from the cookie and returns a fresh access token.
/// </summary>
public class RefreshSessionCommand : IRequest<LoginResponse>
{
    /// <summary>
    /// Gets or sets the raw refresh token from the HttpOnly cookie.
    /// </summary>
    public string RefreshToken { get; set; } = default!;
}

public class RefreshSessionCommandHandler : IRequestHandler<RefreshSessionCommand, LoginResponse>
{
    private readonly IUserSessionIssuer _sessionIssuer;

    public RefreshSessionCommandHandler(IUserSessionIssuer sessionIssuer)
    {
        _sessionIssuer = sessionIssuer;
    }

    /// <inheritdoc/>
    public Task<LoginResponse> Handle(RefreshSessionCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            throw new AppException(IdentityErrorCodes.SessionInvalid);
        }

        return _sessionIssuer.RefreshAsync(request.RefreshToken, cancellationToken);
    }
}

/// <summary>
/// Revokes the session of the authenticated access token and the session identified by the
/// refresh cookie, when both are present. Missing identifiers are a no-op.
/// </summary>
public class LogoutCommand : IRequest<Unit>
{
    /// <summary>
    /// Gets or sets the raw refresh token from the HttpOnly cookie, when present.
    /// </summary>
    public string? RefreshToken { get; set; }

    /// <summary>
    /// Gets or sets the user identifier from a valid access token, when present.
    /// </summary>
    public Guid? UserId { get; set; }

    /// <summary>
    /// Gets or sets the session identifier from a valid access token, when present.
    /// </summary>
    public Guid? SessionId { get; set; }
}

public class LogoutCommandHandler : IRequestHandler<LogoutCommand, Unit>
{
    private readonly ISessionService _sessionService;

    public LogoutCommandHandler(ISessionService sessionService)
    {
        _sessionService = sessionService;
    }

    /// <inheritdoc/>
    public async Task<Unit> Handle(LogoutCommand request, CancellationToken cancellationToken)
    {
        if (request.UserId.HasValue && request.SessionId.HasValue)
        {
            await _sessionService.RevokeAsync(request.UserId.Value, request.SessionId.Value, cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            await _sessionService.RevokeByRefreshTokenAsync(request.RefreshToken, cancellationToken);
        }

        return Unit.Value;
    }
}

/// <summary>
/// Revokes one active session of the specified user.
/// </summary>
public class RevokeUserSessionCommand : IRequest<Unit>
{
    public Guid UserId { get; set; }

    public Guid SessionId { get; set; }
}

public class RevokeUserSessionCommandHandler : IRequestHandler<RevokeUserSessionCommand, Unit>
{
    private readonly ISessionService _sessionService;

    public RevokeUserSessionCommandHandler(ISessionService sessionService)
    {
        _sessionService = sessionService;
    }

    /// <inheritdoc/>
    public async Task<Unit> Handle(RevokeUserSessionCommand request, CancellationToken cancellationToken)
    {
        bool revoked = await _sessionService.RevokeAsync(request.UserId, request.SessionId, cancellationToken);

        if (!revoked)
        {
            throw new AppException(IdentityErrorCodes.SessionNotFound);
        }

        return Unit.Value;
    }
}
