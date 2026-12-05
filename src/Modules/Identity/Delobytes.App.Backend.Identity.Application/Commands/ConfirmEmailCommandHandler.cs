using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Confirms the address of a local account with the token from the email link.
/// </summary>
public class ConfirmEmailCommand : IRequest<Unit>
{
    /// <summary>
    /// Gets or sets the raw token from the link.
    /// </summary>
    public string Token { get; set; } = default!;
}

/// <summary>
/// Handler for ConfirmEmailCommand.
/// </summary>
public class ConfirmEmailCommandHandler : IRequestHandler<ConfirmEmailCommand, Unit>
{
    private readonly IUserTokenRepository _tokenRepository;
    private readonly IUserTokenHasher _tokenHasher;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConfirmEmailCommandHandler"/> class.
    /// </summary>
    public ConfirmEmailCommandHandler(
        IUserTokenRepository tokenRepository,
        IUserTokenHasher tokenHasher,
        TimeProvider timeProvider)
    {
        _tokenRepository = tokenRepository;
        _tokenHasher = tokenHasher;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<Unit> Handle(ConfirmEmailCommand request, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        string tokenHash = _tokenHasher.Hash(request.Token);

        UserToken? token = await _tokenRepository.FindByHashAsync(tokenHash, cancellationToken);

        // One answer for unknown, expired, wrong-purpose and disabled-account cases: telling them
        // apart would turn the link into an account-state oracle.
        // A consumed token is handled separately below: a second click must stay idempotent.
        if (token == null
            || !token.IsFor(UserTokenPurpose.EmailConfirmation)
            || token.IsExpired(now)
            || token.User == null
            || !token.User.IsActive)
        {
            throw new AppException(IdentityErrorCodes.TokenInvalid);
        }

        if (token.IsConsumed)
        {
            // A second click on a link that already worked is not an error. A consumed token of
            // an account that is still unconfirmed means the token was superseded by a newer one.
            if (token.User.EmailConfirmed)
            {
                return Unit.Value;
            }

            throw new AppException(IdentityErrorCodes.TokenInvalid);
        }

        token.Consume(now);
        token.User.ConfirmEmail(now);

        IReadOnlyList<UserToken> siblings = await _tokenRepository.GetActiveAsync(
            token.UserId,
            UserTokenPurpose.EmailConfirmation,
            cancellationToken);

        foreach (UserToken sibling in siblings)
        {
            if (sibling.Id != token.Id)
            {
                sibling.Consume(now);
            }
        }

        await _tokenRepository.SaveChangesAsync(cancellationToken);

        return Unit.Value;
    }
}
