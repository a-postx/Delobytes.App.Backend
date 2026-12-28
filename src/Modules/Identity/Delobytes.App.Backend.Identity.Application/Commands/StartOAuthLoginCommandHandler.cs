using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Identity.Application.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Application.Services;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Handles starting an OAuth 2.0 login. Server-side state, PKCE verifier and browser binding are
/// created here; the client only receives the authorization URL and the binding token.
/// </summary>
public class StartOAuthLoginCommandHandler : IRequestHandler<StartOAuthLoginCommand, StartOAuthLoginResponse>
{
    private readonly IReadOnlyDictionary<OAuthProviderKind, IOAuthProvider> _providers;
    private readonly IOAuthLoginRepository _loginRepository;
    private readonly OAuthOptions _options;
    private readonly TimeProvider _timeProvider;

    public StartOAuthLoginCommandHandler(
        IEnumerable<IOAuthProvider> providers,
        IOAuthLoginRepository loginRepository,
        IOptions<OAuthOptions> options,
        TimeProvider timeProvider)
    {
        _providers = providers.ToDictionary(provider => provider.Kind);
        _loginRepository = loginRepository;
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<StartOAuthLoginResponse> Handle(
        StartOAuthLoginCommand request,
        CancellationToken cancellationToken)
    {
        if (!_providers.TryGetValue(request.Provider, out IOAuthProvider? provider) || !provider.IsConfigured)
        {
            throw new AppException(IdentityErrorCodes.OAuthProviderNotConfigured);
        }

        string state = OAuthPkce.CreateToken();
        string codeVerifier = OAuthPkce.CreateCodeVerifier();
        string bindingToken = OAuthPkce.CreateToken();
        DateTimeOffset now = _timeProvider.GetUtcNow();

        OAuthAuthorizationState stateEntity = new OAuthAuthorizationState
        {
            Id = EntityId.New(),
            StateHash = OAuthPkce.Hash(state),
            Provider = provider.Kind.ToString(),
            RedirectUri = provider.RedirectUri,
            CodeVerifier = codeVerifier,
            BindingHash = OAuthPkce.Hash(bindingToken),
            CreatedAt = now,
            ExpiresAt = now.Add(_options.StateLifetime),
        };

        _loginRepository.AddState(stateEntity);
        await _loginRepository.SaveChangesAsync(cancellationToken);

        return new StartOAuthLoginResponse
        {
            AuthorizationUrl = provider.BuildAuthorizationUrl(state, OAuthPkce.CreateCodeChallenge(codeVerifier)),
            BindingToken = bindingToken,
        };
    }
}
