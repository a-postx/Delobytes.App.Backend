using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Notifications;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Application.Services;
using Delobytes.App.Backend.Identity.Domain;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Command to register a new user with email/password.
/// </summary>
public class RegisterCommand : IRequest<RegisterResponse>
{
    /// <summary>
    /// Gets or sets the email address.
    /// </summary>
    public string Email { get; set; } = default!;

    /// <summary>
    /// Gets or sets the password.
    /// </summary>
    public string Password { get; set; } = default!;

    /// <summary>
    /// Gets or sets the display name.
    /// </summary>
    public string? DisplayName { get; set; }
}

/// <summary>
/// Response from register command. A session is returned for a new account; the confirmation
/// path returns no token at all, which is how the client tells the outcomes apart.
/// </summary>
public class RegisterResponse
{
    /// <summary>
    /// Gets or sets the JWT access token, or <see langword="null"/> when the address already
    /// belongs to an unconfirmed account.
    /// </summary>
    public string? AccessToken { get; set; }

    /// <summary>
    /// Gets or sets the created user identifier, or <see langword="null"/> when no account was
    /// created by this call.
    /// </summary>
    public Guid? UserId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether registration was successful.
    /// </summary>
    public bool Success { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the user needs to set up a tenant.
    /// </summary>
    public bool RequiresTenantSetup { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the client should expect a confirmation email.
    /// True both for a freshly created account and for a repeated registration of an unconfirmed one.
    /// </summary>
    public bool EmailConfirmationRequired { get; set; }
}

/// <summary>
/// Handler for RegisterCommand.
/// </summary>
public class RegisterCommandHandler : IRequestHandler<RegisterCommand, RegisterResponse>
{
    private const string LocalProvider = "Local";

    private readonly IUserRepository _userRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IUserSessionIssuer _sessionIssuer;
    private readonly IUserTokenRepository _tokenRepository;
    private readonly IUserTokenHasher _tokenHasher;
    private readonly IEmailOutbox _emailOutbox;
    private readonly IdentityOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RegisterCommandHandler> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="RegisterCommandHandler"/> class.
    /// </summary>
    public RegisterCommandHandler(
        IUserRepository userRepository,
        IPasswordHasher passwordHasher,
        IUserSessionIssuer sessionIssuer,
        IUserTokenRepository tokenRepository,
        IUserTokenHasher tokenHasher,
        IEmailOutbox emailOutbox,
        IOptions<IdentityOptions> options,
        TimeProvider timeProvider,
        ILogger<RegisterCommandHandler> logger)
    {
        _userRepository = userRepository;
        _passwordHasher = passwordHasher;
        _sessionIssuer = sessionIssuer;
        _tokenRepository = tokenRepository;
        _tokenHasher = tokenHasher;
        _emailOutbox = emailOutbox;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task<RegisterResponse> Handle(RegisterCommand request, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();

        User? existing = await _userRepository.FindByEmailAsync(request.Email, LocalProvider, cancellationToken);

        if (existing != null)
        {
            if (existing.EmailConfirmed)
            {
                throw new AppException(IdentityErrorCodes.EmailAlreadyExists);
            }

            // The address is typed, not proven, so a repeated registration must not take the
            // account over by replacing the password. Only a new confirmation link is issued.
            await SendConfirmationAsync(existing, now, cancellationToken);

            return new RegisterResponse
            {
                UserId = null,
                AccessToken = null,
                Success = true,
                RequiresTenantSetup = false,
                EmailConfirmationRequired = true,
            };
        }

        User user = new User
        {
            Id = EntityId.New(),
            ExternalId = request.Email,
            IdentityProvider = LocalProvider,
            Email = request.Email,
            NormalizedEmail = EmailNormalizer.Normalize(request.Email),
            DisplayName = request.DisplayName ?? request.Email,
            PasswordHash = _passwordHasher.Hash(request.Password),
            CreatedAt = now,
            IsActive = true,
            EmailConfirmed = false,
        };

        _userRepository.Add(user);

        // The issuer saves the user, so the token below already has a persisted parent row.
        LoginResponse session = await _sessionIssuer.IssueAsync(user, cancellationToken);

        await SendConfirmationAsync(user, now, cancellationToken);

        return new RegisterResponse
        {
            UserId = session.UserId,
            Success = true,
            AccessToken = session.AccessToken,
            RequiresTenantSetup = session.RequiresTenantSetup,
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
