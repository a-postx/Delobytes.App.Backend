using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Notifications;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Application.Services;
using Delobytes.App.Backend.Identity.Domain;
using Delobytes.App.Backend.Identity.Domain.Constants;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;
using DomainEntities = Delobytes.App.Backend.Identity.Domain.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Command to register a new user with email/password.
/// </summary>
public class RegisterCommand : IRequest<RegisterResponse>
{
    public string Email { get; set; } = default!;

    public string Password { get; set; } = default!;

    public string? DisplayName { get; set; }
}

/// <summary>
/// Response from register command. The result is identical for every outcome, so it cannot be
/// used to discover whether an address already has an account. Registration never issues a
/// session; the user signs in after confirming the address.
/// </summary>
public class RegisterResponse
{
    /// <summary>
    /// Gets or sets the JWT access token; always <see langword="null"/> for registration.
    /// </summary>
    public string? AccessToken { get; set; }

    /// <summary>
    /// Gets or sets the created user identifier; always <see langword="null"/> for registration.
    /// </summary>
    public Guid? UserId { get; set; }

    public bool Success { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the user needs to set up a tenant; always false.
    /// </summary>
    public bool RequiresTenantSetup { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the client should expect a confirmation email.
    /// </summary>
    public bool EmailConfirmationRequired { get; set; }
}

public class RegisterCommandHandler : IRequestHandler<RegisterCommand, RegisterResponse>
{
    private const string LocalProvider = "Local";

    private readonly IUserRepository _userRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IUserTokenRepository _tokenRepository;
    private readonly IUserTokenHasher _tokenHasher;
    private readonly IUserLegalAcceptanceRepository _userLegalAcceptanceRepository;
    private readonly IEmailOutbox _emailOutbox;
    private readonly IdentityOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RegisterCommandHandler> _logger;

    public RegisterCommandHandler(
        IUserRepository userRepository,
        IPasswordHasher passwordHasher,
        IUserTokenRepository tokenRepository,
        IUserTokenHasher tokenHasher,
        IUserLegalAcceptanceRepository userLegalAcceptanceRepository,
        IEmailOutbox emailOutbox,
        IOptions<IdentityOptions> options,
        TimeProvider timeProvider,
        ILogger<RegisterCommandHandler> logger)
    {
        _userRepository = userRepository;
        _passwordHasher = passwordHasher;
        _tokenRepository = tokenRepository;
        _tokenHasher = tokenHasher;
        _userLegalAcceptanceRepository = userLegalAcceptanceRepository;
        _emailOutbox = emailOutbox;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task<RegisterResponse> Handle(RegisterCommand request, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();

        // Hash before the account lookup and discard the result for existing addresses, so
        // registration timing does not reveal whether an account exists.
        string passwordHash = _passwordHasher.Hash(request.Password);

        User? existing = await _userRepository.FindByEmailAsync(request.Email, LocalProvider, cancellationToken);

        if (existing != null)
        {
            if (!existing.EmailConfirmed)
            {
                // The address is typed, not proven, so a repeated registration must not take the
                // account over by replacing the password. Only a new confirmation link is issued.
                await SendConfirmationAsync(existing, now, cancellationToken);
            }

            return CreateResponse();
        }

        User user = new User
        {
            Id = EntityId.New(),
            ExternalId = request.Email,
            IdentityProvider = LocalProvider,
            Email = request.Email,
            NormalizedEmail = EmailNormalizer.Normalize(request.Email),
            DisplayName = request.DisplayName ?? request.Email,
            PasswordHash = passwordHash,
            CreatedAt = now,
            IsActive = true,
            EmailConfirmed = false,
        };

        _userRepository.Add(user);
        _userLegalAcceptanceRepository.Add(new DomainEntities.UserLegalAcceptance
        {
            Id = EntityId.New(),
            UserId = user.Id,
            OfferVersion = LegalDocumentVersions.Offer,
            PrivacyPolicyVersion = LegalDocumentVersions.PrivacyPolicy,
            AcceptedAt = now,
        });
        await _userRepository.SaveChangesAsync(cancellationToken);

        await SendConfirmationAsync(user, now, cancellationToken);

        return CreateResponse();
    }

    private static RegisterResponse CreateResponse()
    {
        return new RegisterResponse
        {
            UserId = null,
            AccessToken = null,
            Success = true,
            RequiresTenantSetup = false,
            EmailConfirmationRequired = true,
        };
    }

    private async Task SendConfirmationAsync(User user, DateTimeOffset now, CancellationToken cancellationToken)
    {
        TimeSpan cooldown = TimeSpan.FromSeconds(_options.EmailConfirmationResendCooldownSeconds);

        IReadOnlyList<UserToken> active = await _tokenRepository.GetActiveAsync(
            user.Id,
            UserTokenPurpose.EmailConfirmation,
            cancellationToken);

        if (active.Any(t => now - t.CreatedAt < cooldown))
        {
            return;
        }

        IssuedUserToken issued = await UserTokenIssuance.IssueAsync(
            _tokenRepository,
            _tokenHasher,
            user.Id,
            UserTokenPurpose.EmailConfirmation,
            now,
            TimeSpan.FromHours(_options.EmailConfirmationTtlHours),
            cancellationToken);

        await _tokenRepository.SaveChangesAsync(cancellationToken);

        EmailRequest email = new EmailRequest
        {
            Purpose = EmailPurpose.EmailConfirmation,
            ToEmail = user.Email,
            ToName = user.DisplayName,
            DedupeKey = EmailDedupeKey.ForToken("email_confirmation", issued.Token.Id),
            Data = new Dictionary<string, string>
            {
                ["token"] = issued.RawToken,
            },
        };

        try
        {
            await _emailOutbox.EnqueueAsync(email, cancellationToken);
        }
        catch (Exception ex)
        {
            // The account and the token are already committed and the user can request another
            // link, so a failing outbox must not fail registration.
            _logger.LogError(ex, "Failed to enqueue {Purpose} email.", email.Purpose);
        }
    }
}
