using Delobytes.App.Backend.Contracts.Notifications;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Application.Services;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Re-sends the confirmation email. Anonymous and always successful: the endpoint answers the
/// same way for every input so it cannot be used to discover which addresses have accounts.
/// </summary>
public class ResendEmailConfirmationCommand : IRequest<Unit>
{
    /// <summary>
    /// Gets or sets the email address to send the confirmation link to.
    /// </summary>
    public string Email { get; set; } = default!;
}

/// <summary>
/// Handler for ResendEmailConfirmationCommand.
/// </summary>
public class ResendEmailConfirmationCommandHandler : IRequestHandler<ResendEmailConfirmationCommand, Unit>
{
    private const string LocalProvider = "Local";

    private readonly IUserRepository _userRepository;
    private readonly IUserTokenRepository _tokenRepository;
    private readonly IUserTokenHasher _tokenHasher;
    private readonly IEmailOutbox _emailOutbox;
    private readonly IdentityOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ResendEmailConfirmationCommandHandler> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ResendEmailConfirmationCommandHandler"/> class.
    /// </summary>
    public ResendEmailConfirmationCommandHandler(
        IUserRepository userRepository,
        IUserTokenRepository tokenRepository,
        IUserTokenHasher tokenHasher,
        IEmailOutbox emailOutbox,
        IOptions<IdentityOptions> options,
        TimeProvider timeProvider,
        ILogger<ResendEmailConfirmationCommandHandler> logger)
    {
        _userRepository = userRepository;
        _tokenRepository = tokenRepository;
        _tokenHasher = tokenHasher;
        _emailOutbox = emailOutbox;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task<Unit> Handle(ResendEmailConfirmationCommand request, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();

        User? user = await _userRepository.FindByEmailAsync(request.Email, LocalProvider, cancellationToken);

        // No account, OAuth-only account or already confirmed account: nothing to send, and the
        // caller learns nothing from the outcome.
        if (user == null || user.EmailConfirmed || !user.IsActive)
        {
            return Unit.Value;
        }

        TimeSpan cooldown = TimeSpan.FromSeconds(_options.EmailConfirmationResendCooldownSeconds);

        IReadOnlyList<UserToken> active = await _tokenRepository.GetActiveAsync(
            user.Id,
            UserTokenPurpose.EmailConfirmation,
            cancellationToken);

        if (active.Any(t => t.WasIssuedWithin(cooldown, now)))
        {
            // Deliberately not 429: the status would reveal that the account exists and is unconfirmed.
            return Unit.Value;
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
            _logger.LogError(ex, "Failed to enqueue {Purpose} email.", email.Purpose);
        }

        return Unit.Value;
    }
}
