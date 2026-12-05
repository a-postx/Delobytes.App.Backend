using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Command to authenticate a local user with email and password.
/// External identities are authenticated only by the OAuth callback handler.
/// </summary>
public class LoginCommand : IRequest<LoginResponse>
{
    /// <summary>
    /// Gets or sets the email address.
    /// </summary>
    public string Email { get; set; } = default!;

    /// <summary>
    /// Gets or sets the password.
    /// </summary>
    public string Password { get; set; } = default!;
}

/// <summary>
/// Handler for LoginCommand.
/// </summary>
public class LoginCommandHandler : IRequestHandler<LoginCommand, LoginResponse>
{
    private const string LocalProvider = "Local";

    private readonly IUserRepository _userRepository;
    private readonly IUserSessionIssuer _sessionIssuer;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IdentityOptions _options;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="LoginCommandHandler"/> class.
    /// </summary>
    public LoginCommandHandler(
        IUserRepository userRepository,
        IUserSessionIssuer sessionIssuer,
        IPasswordHasher passwordHasher,
        IOptions<IdentityOptions> options,
        TimeProvider timeProvider)
    {
        _userRepository = userRepository;
        _sessionIssuer = sessionIssuer;
        _passwordHasher = passwordHasher;
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<LoginResponse> Handle(LoginCommand request, CancellationToken cancellationToken)
    {
        User? user = await _userRepository.FindByEmailAsync(request.Email, LocalProvider, cancellationToken);

        // Verify the password before reporting the account state, so an unknown email
        // and a disabled account answer differently only to someone holding the password.
        if (user == null
            || string.IsNullOrEmpty(user.PasswordHash)
            || !_passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            throw new UnauthorizedAccessException("Неверный адрес или пароль.");
        }

        if (!user.IsActive)
        {
            throw new AppException(ErrorCodes.Common.Forbidden, "Учётная запись отключена. Обратитесь к администратору.");
        }

        // The soft gate sits after the password check for the same reason: without the password
        // it must not reveal whether the account exists or what state it is in.
        TimeSpan confirmationGrace = TimeSpan.FromDays(_options.EmailConfirmationGraceDays);

        if (user.IsConfirmationExpired(_timeProvider.GetUtcNow(), confirmationGrace))
        {
            throw new AppException(IdentityErrorCodes.EmailConfirmationRequired);
        }

        return await _sessionIssuer.IssueAsync(user, cancellationToken);
    }
}
