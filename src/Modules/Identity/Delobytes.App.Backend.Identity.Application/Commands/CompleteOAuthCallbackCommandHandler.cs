using System.Text.Json;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Application.Services;
using Delobytes.App.Backend.Identity.Domain;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Handles the server-side OAuth callback: consumes the state exactly once, checks the browser
/// binding and provider, exchanges the code using the stored redirect URI and PKCE verifier,
/// resolves or creates the local user, and issues a one-time login ticket instead of a JWT.
/// </summary>
public class CompleteOAuthCallbackCommandHandler : IRequestHandler<CompleteOAuthCallbackCommand, CompleteOAuthCallbackResponse>
{
    private readonly IReadOnlyDictionary<OAuthProviderKind, IOAuthProvider> _providers;
    private readonly IUserRepository _userRepository;
    private readonly IOAuthLoginRepository _loginRepository;
    private readonly OAuthOptions _options;
    private readonly TimeProvider _timeProvider;

    public CompleteOAuthCallbackCommandHandler(
        IEnumerable<IOAuthProvider> providers,
        IUserRepository userRepository,
        IOAuthLoginRepository loginRepository,
        IOptions<OAuthOptions> options,
        TimeProvider timeProvider)
    {
        _providers = providers.ToDictionary(provider => provider.Kind);
        _userRepository = userRepository;
        _loginRepository = loginRepository;
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<CompleteOAuthCallbackResponse> Handle(
        CompleteOAuthCallbackCommand request,
        CancellationToken cancellationToken)
    {
        if (!_providers.TryGetValue(request.Provider, out IOAuthProvider? provider) || !provider.IsConfigured)
        {
            throw new AppException(IdentityErrorCodes.OAuthProviderNotConfigured);
        }

        if (string.IsNullOrWhiteSpace(request.Code)
            || string.IsNullOrWhiteSpace(request.State)
            || string.IsNullOrWhiteSpace(request.BindingToken))
        {
            throw new AppException(IdentityErrorCodes.OAuthStateInvalid);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        OAuthAuthorizationState? state = await _loginRepository.ConsumeStateAsync(
            OAuthPkce.Hash(request.State),
            now,
            cancellationToken);

        if (state is null
            || !OAuthPkce.FixedTimeEquals(state.BindingHash, OAuthPkce.Hash(request.BindingToken))
            || !string.Equals(state.Provider, provider.Kind.ToString(), StringComparison.Ordinal))
        {
            throw new AppException(IdentityErrorCodes.OAuthStateInvalid);
        }

        OAuthUserInfo userInfo;

        try
        {
            userInfo = await provider.AuthorizeAsync(
                request.Code,
                state.RedirectUri,
                state.CodeVerifier,
                cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException or JsonException)
        {
            throw new AppException(IdentityErrorCodes.OAuthLoginFailed, innerException: exception);
        }

        User? user = await ResolveOrCreateUserAsync(provider, userInfo, now, cancellationToken);

        string ticket = OAuthPkce.CreateToken();

        _loginRepository.AddTicket(new OAuthLoginTicket
        {
            Id = EntityId.New(),
            UserId = user.Id,
            TicketHash = OAuthPkce.Hash(ticket),
            BindingHash = OAuthPkce.Hash(request.BindingToken),
            CreatedAt = now,
            ExpiresAt = now.Add(_options.TicketLifetime),
        });

        await _loginRepository.SaveChangesAsync(cancellationToken);

        return new CompleteOAuthCallbackResponse { Ticket = ticket };
    }

    private async Task<User> ResolveOrCreateUserAsync(
        IOAuthProvider provider,
        OAuthUserInfo userInfo,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        User? user = await _userRepository.FindByExternalIdAsync(
            userInfo.ExternalId,
            provider.IdentityProviderName,
            cancellationToken);

        if (user != null)
        {
            if (!user.IsActive)
            {
                throw new AppException(IdentityErrorCodes.AccountDisabled);
            }

            return user;
        }

        if (!string.IsNullOrWhiteSpace(userInfo.Email))
        {
            User? sameEmail = await _userRepository.FindByEmailAsync(
                userInfo.Email,
                provider.IdentityProviderName,
                cancellationToken);

            if (sameEmail != null)
            {
                throw new AppException(ErrorCodes.Common.Conflict, "Аккаунт с таким email уже существует.");
            }
        }

        user = new User
        {
            Id = EntityId.New(),
            ExternalId = userInfo.ExternalId,
            IdentityProvider = provider.IdentityProviderName,
            Email = userInfo.Email,
            NormalizedEmail = EmailNormalizer.Normalize(userInfo.Email),
            CreatedAt = now,
            IsActive = true,

            // The provider verified the address before issuing the profile, so asking the
            // user to confirm it again would only add noise.
            EmailConfirmed = true,
            EmailConfirmedAt = now,
        };

        _userRepository.Add(user);

        return user;
    }
}
