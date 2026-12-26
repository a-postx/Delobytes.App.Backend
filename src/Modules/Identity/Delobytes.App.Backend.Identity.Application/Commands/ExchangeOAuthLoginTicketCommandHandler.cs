using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Services;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Exchanges a one-time OAuth login ticket for a local session. Keeps the JWT out of redirect
/// URLs: the token is only issued in the response body of this short-lived call.
/// </summary>
public class ExchangeOAuthLoginTicketCommandHandler : IRequestHandler<ExchangeOAuthLoginTicketCommand, LoginResponse>
{
    private readonly IOAuthLoginRepository _loginRepository;
    private readonly IUserRepository _userRepository;
    private readonly IUserSessionIssuer _sessionIssuer;
    private readonly TimeProvider _timeProvider;

    public ExchangeOAuthLoginTicketCommandHandler(
        IOAuthLoginRepository loginRepository,
        IUserRepository userRepository,
        IUserSessionIssuer sessionIssuer,
        TimeProvider timeProvider)
    {
        _loginRepository = loginRepository;
        _userRepository = userRepository;
        _sessionIssuer = sessionIssuer;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<LoginResponse> Handle(
        ExchangeOAuthLoginTicketCommand request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Ticket) || string.IsNullOrWhiteSpace(request.BindingToken))
        {
            throw new AppException(IdentityErrorCodes.OAuthTicketInvalid);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        OAuthLoginTicket? ticket = await _loginRepository.ConsumeTicketAsync(
            OAuthPkce.Hash(request.Ticket),
            OAuthPkce.Hash(request.BindingToken),
            now,
            cancellationToken);

        if (ticket is null)
        {
            throw new AppException(IdentityErrorCodes.OAuthTicketInvalid);
        }

        User? user = await _userRepository.FindByIdAsync(ticket.UserId, cancellationToken);

        if (user is null)
        {
            throw new AppException(IdentityErrorCodes.OAuthTicketInvalid);
        }

        if (!user.IsActive)
        {
            throw new AppException(IdentityErrorCodes.AccountDisabled);
        }

        return await _sessionIssuer.IssueAsync(user, cancellationToken);
    }
}
