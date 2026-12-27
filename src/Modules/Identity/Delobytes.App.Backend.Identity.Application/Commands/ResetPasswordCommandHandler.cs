using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Sets a new password with the token from the reset email and revokes every existing session.
/// </summary>
public class ResetPasswordCommand : IRequest<Unit>
{
    /// <summary>
    /// Gets or sets the raw token from the link.
    /// </summary>
    public string Token { get; set; } = default!;

    public string NewPassword { get; set; } = default!;
}

public class ResetPasswordCommandHandler : IRequestHandler<ResetPasswordCommand, Unit>
{
    private readonly IUserTokenRepository _tokenRepository;
    private readonly IUserTokenHasher _tokenHasher;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IUserAuthorizationCache _authorizationCache;
    private readonly ISessionService _sessionService;
    private readonly IIdentityTransactionFactory _transactionFactory;
    private readonly TimeProvider _timeProvider;

    public ResetPasswordCommandHandler(
        IUserTokenRepository tokenRepository,
        IUserTokenHasher tokenHasher,
        IPasswordHasher passwordHasher,
        IUserAuthorizationCache authorizationCache,
        ISessionService sessionService,
        IIdentityTransactionFactory transactionFactory,
        TimeProvider timeProvider)
    {
        _tokenRepository = tokenRepository;
        _tokenHasher = tokenHasher;
        _passwordHasher = passwordHasher;
        _authorizationCache = authorizationCache;
        _sessionService = sessionService;
        _transactionFactory = transactionFactory;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<Unit> Handle(ResetPasswordCommand request, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        string tokenHash = _tokenHasher.Hash(request.Token);

        UserToken? token = await _tokenRepository.FindByHashAsync(tokenHash, cancellationToken);

        // A local account can lose its password hash only by hand; without one there is nothing
        // to reset, and the token is refused like any other invalid link.
        if (token == null
            || !token.IsFor(UserTokenPurpose.PasswordReset)
            || !token.IsActive(now)
            || token.User == null
            || !token.User.IsActive
            || !token.User.CanChangePassword)
        {
            throw new AppException(IdentityErrorCodes.TokenInvalid);
        }

        User user = token.User;

        await using IIdentityTransaction transaction = await _transactionFactory.BeginAsync(cancellationToken);
        try
        {
            user.SetPassword(_passwordHasher.Hash(request.NewPassword), now);

            // Following the link proves control of the mailbox, so it confirms the address as well;
            // otherwise a user who never found the confirmation email stays trapped after the grace period.
            user.ConfirmEmail(now);

            token.Consume(now);

            IReadOnlyList<UserToken> siblings = await _tokenRepository.GetActiveAsync(
                user.Id,
                UserTokenPurpose.PasswordReset,
                cancellationToken);

            foreach (UserToken sibling in siblings)
            {
                if (sibling.Id != token.Id)
                {
                    sibling.Consume(now);
                }
            }

            await _tokenRepository.SaveChangesAsync(cancellationToken);
            await _sessionService.RevokeAllForUserAsync(user.Id, "password_reset", cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }

        _authorizationCache.InvalidateUser(user.Id);

        return Unit.Value;
    }
}
