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
/// Starts a password reset. Anonymous and always successful, whatever happens downstream.
/// </summary>
public class ForgotPasswordCommand : IRequest<Unit>
{
    /// <summary>
    /// Gets or sets the email address of the account.
    /// </summary>
    public string Email { get; set; } = default!;
}

/// <summary>
/// Handler for ForgotPasswordCommand.
/// </summary>
public class ForgotPasswordCommandHandler : IRequestHandler<ForgotPasswordCommand, Unit>
{
    private const string LocalProvider = "Local";

    private readonly IUserRepository _userRepository;
    private readonly IUserTokenRepository _tokenRepository;
    private readonly IUserTokenHasher _tokenHasher;
    private readonly IEmailOutbox _emailOutbox;
    private readonly IdentityOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ForgotPasswordCommandHandler> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ForgotPasswordCommandHandler"/> class.
    /// </summary>
    public ForgotPasswordCommandHandler(
        IUserRepository userRepository,
        IUserTokenRepository tokenRepository,
        IUserTokenHasher tokenHasher,
        IEmailOutbox emailOutbox,
        IOptions<IdentityOptions> options,
        TimeProvider timeProvider,
        ILogger<ForgotPasswordCommandHandler> logger)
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
    public async Task<Unit> Handle(ForgotPasswordCommand request, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();

        User? user = await _userRepository.FindByEmailAsync(request.Email, LocalProvider, cancellationToken);

        if (user == null || !user.IsActive || !user.CanChangePassword)
        {
            return Unit.Value;
        }

        TimeSpan cooldown = TimeSpan.FromSeconds(_options.PasswordResetCooldownSeconds);

        IReadOnlyList<UserToken> active = await _tokenRepository.GetActiveAsync(
            user.Id,
            UserTokenPurpose.PasswordReset,
            cancellationToken);

        if (active.Any(t => t.WasIssuedWithin(cooldown, now)))
        {
            return Unit.Value;
        }

        IssuedUserToken issued = await UserTokenIssuance.IssueAsync(
            _tokenRepository,
            _tokenHasher,
            user.Id,
            UserTokenPurpose.PasswordReset,
            now,
            TimeSpan.FromMinutes(_options.PasswordResetTtlMinutes),
            cancellationToken);

        await _tokenRepository.SaveChangesAsync(cancellationToken);

        EmailRequest email = new EmailRequest
        {
            Purpose = EmailPurpose.PasswordReset,
            ToEmail = user.Email,
            ToName = user.DisplayName,
            DedupeKey = EmailDedupeKey.ForToken("password_reset", issued.Token.Id),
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
