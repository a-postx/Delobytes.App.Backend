using System.Text.Json;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Identity.Application.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Application.Services;
using Delobytes.App.Backend.Identity.Domain;
using Delobytes.App.Backend.Identity.Domain.Constants;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Handles the server-side OAuth callback: atomically consumes the state only when the browser
/// binding and provider match (a mismatch does not burn the pending login), exchanges the code
/// using the stored redirect URI and PKCE verifier, resolves or creates the local user, and
/// issues a one-time login ticket instead of a JWT.
/// </summary>
public class CompleteOAuthCallbackCommandHandler : IRequestHandler<CompleteOAuthCallbackCommand, CompleteOAuthCallbackResponse>
{
    private const int MaxExternalIdLength = 500;
    private const int MaxEmailLength = 256;

    private readonly IReadOnlyDictionary<OAuthProviderKind, IOAuthProvider> _providers;
    private readonly IUserRepository _userRepository;
    private readonly IOAuthLoginRepository _loginRepository;
    private readonly IUserLegalAcceptanceRepository _userLegalAcceptanceRepository;
    private readonly OAuthOptions _options;
    private readonly TimeProvider _timeProvider;

    public CompleteOAuthCallbackCommandHandler(
        IEnumerable<IOAuthProvider> providers,
        IUserRepository userRepository,
        IOAuthLoginRepository loginRepository,
        IUserLegalAcceptanceRepository userLegalAcceptanceRepository,
        IOptions<OAuthOptions> options,
        TimeProvider timeProvider)
    {
        _providers = providers.ToDictionary(provider => provider.Kind);
        _userRepository = userRepository;
        _loginRepository = loginRepository;
        _userLegalAcceptanceRepository = userLegalAcceptanceRepository;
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
            OAuthPkce.Hash(request.BindingToken),
            provider.Kind.ToString(),
            now,
            cancellationToken);

        if (state is null)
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

        // A profile without a stable external identifier cannot be mapped to a user, and an
        // empty value would collapse all such profiles into one account. The limits match the
        // Users columns so an anomalous payload fails as a login error instead of a DB error.
        if (userInfo is null
            || string.IsNullOrWhiteSpace(userInfo.ExternalId)
            || userInfo.ExternalId.Length > MaxExternalIdLength
            || (userInfo.Email?.Length ?? 0) > MaxEmailLength)
        {
            throw new AppException(IdentityErrorCodes.OAuthLoginFailed);
        }

        (User user, bool created) = await ResolveOrCreateUserAsync(provider, userInfo, now, cancellationToken);

        if (created)
        {
            _userLegalAcceptanceRepository.Add(new UserLegalAcceptance
            {
                Id = EntityId.New(),
                UserId = user.Id,
                OfferVersion = LegalDocumentVersions.Offer,
                PrivacyPolicyVersion = LegalDocumentVersions.PrivacyPolicy,
                AcceptedAt = now,
            });
        }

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

    private async Task<(User User, bool Created)> ResolveOrCreateUserAsync(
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

            // A later provider confirmation upgrades the address; a confirmed address is never
            // downgraded, and the email must still be the same address.
            if (!user.EmailConfirmed
                && userInfo.EmailVerified
                && !string.IsNullOrWhiteSpace(userInfo.Email)
                && user.HasEmail(userInfo.Email))
            {
                user.ConfirmEmail(now);
            }

            return (user, false);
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

            // Google decides this by email_verified; Yandex ID exposes no verification flag,
            // so its provider reports the address as confirmed by product decision.
            EmailConfirmed = userInfo.EmailVerified,
            EmailConfirmedAt = userInfo.EmailVerified ? now : null,
        };

        _userRepository.Add(user);

        return (user, true);
    }
}
