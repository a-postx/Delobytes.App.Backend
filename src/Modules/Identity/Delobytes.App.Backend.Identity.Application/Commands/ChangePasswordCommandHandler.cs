using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Changes the password of a local user and revokes tokens issued before the change.
/// </summary>
public class ChangePasswordCommand : IRequest<Unit>
{
    /// <summary>
    /// Gets or sets the authenticated user identifier.
    /// </summary>
    public Guid UserId { get; set; }

    public string CurrentPassword { get; set; } = default!;

    public string NewPassword { get; set; } = default!;
}

public class ChangePasswordCommandHandler : IRequestHandler<ChangePasswordCommand, Unit>
{
    private readonly IUserRepository _userRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IUserAuthorizationCache _authorizationCache;
    private readonly ISessionService _sessionService;
    private readonly IIdentityTransactionFactory _transactionFactory;
    private readonly TimeProvider _timeProvider;

    public ChangePasswordCommandHandler(
        IUserRepository userRepository,
        IPasswordHasher passwordHasher,
        IUserAuthorizationCache authorizationCache,
        ISessionService sessionService,
        IIdentityTransactionFactory transactionFactory,
        TimeProvider timeProvider)
    {
        _userRepository = userRepository;
        _passwordHasher = passwordHasher;
        _authorizationCache = authorizationCache;
        _sessionService = sessionService;
        _transactionFactory = transactionFactory;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<Unit> Handle(ChangePasswordCommand request, CancellationToken cancellationToken)
    {
        User? user = await _userRepository.FindByIdAsync(request.UserId, cancellationToken)
            ?? throw new UnauthorizedAccessException("Пользователь не найден.");

        if (!user.CanChangePassword)
        {
            throw new AppException(ErrorCodes.Common.ValidationFailed, "Для этого аккаунта пароль не задан.");
        }

        if (!_passwordHasher.Verify(request.CurrentPassword, user.PasswordHash!))
        {
            // 422 rather than 401: the caller is authenticated, only the submitted password is wrong.
            throw new AppException(ErrorCodes.Common.ValidationFailed, "Текущий пароль неверен.");
        }

        await using IIdentityTransaction transaction = await _transactionFactory.BeginAsync(cancellationToken);
        try
        {
            user.SetPassword(_passwordHasher.Hash(request.NewPassword), _timeProvider.GetUtcNow());
            await _userRepository.SaveChangesAsync(cancellationToken);
            await _sessionService.RevokeAllForUserAsync(user.Id, "password_changed", cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }

        _authorizationCache.InvalidateUser(user.Id);

        return Unit.Value;
    }
}
