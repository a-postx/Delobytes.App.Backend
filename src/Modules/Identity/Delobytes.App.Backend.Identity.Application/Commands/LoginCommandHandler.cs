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
    public string Email { get; set; } = default!;

    public string Password { get; set; } = default!;
}

public class LoginCommandHandler : IRequestHandler<LoginCommand, LoginResponse>
{
    private const string LocalProvider = "Local";

    // Valid BCrypt hash with the default work factor: unknown and passwordless accounts still
    // pay the same verification cost as a wrong password.
    private const string DummyPasswordHash = "$2a$11$rDT2aq7JVW31KojAixHQiu9us8qM40NM4VIRRk4PhfzzvQ2V8n6x6";

    private readonly IUserRepository _userRepository;
    private readonly IUserSessionIssuer _sessionIssuer;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IdentityOptions _options;
    private readonly TimeProvider _timeProvider;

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
        string? storedHash = user?.PasswordHash;
        string hashToVerify = string.IsNullOrEmpty(storedHash) ? DummyPasswordHash : storedHash;
        bool passwordValid = _passwordHasher.Verify(request.Password, hashToVerify);

        if (user == null || string.IsNullOrEmpty(storedHash) || !passwordValid)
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
