using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Queries;

/// <summary>
/// Returns the active sessions of the current user.
/// </summary>
public class GetUserSessionsQuery : IRequest<GetUserSessionsResponse>
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the session of the current access token, used to mark the current row.
    /// </summary>
    public Guid? CurrentSessionId { get; set; }

    public int Page { get; set; } = DefaultPage;

    public int PageSize { get; set; } = DefaultPageSize;
}

/// <summary>
/// Active sessions of a user.
/// </summary>
public class GetUserSessionsResponse
{
    public List<UserSessionInfo> Items { get; set; } = new List<UserSessionInfo>();

    public int TotalCount { get; set; }

    public int Page { get; set; }

    public int PageSize { get; set; }

    public bool HasMore { get; set; }
}

/// <summary>
/// One active session shown in the user settings.
/// </summary>
public class UserSessionInfo
{
    public Guid Id { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset LastUsedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public string? UserAgent { get; set; }

    public string? IpAddress { get; set; }

    public bool IsCurrent { get; set; }
}

public class GetUserSessionsQueryHandler : IRequestHandler<GetUserSessionsQuery, GetUserSessionsResponse>
{
    private readonly ISessionService _sessionService;

    public GetUserSessionsQueryHandler(ISessionService sessionService)
    {
        _sessionService = sessionService;
    }

    /// <inheritdoc/>
    public async Task<GetUserSessionsResponse> Handle(
        GetUserSessionsQuery request,
        CancellationToken cancellationToken)
    {
        int page = request.Page > 0 ? request.Page : GetUserSessionsQuery.DefaultPage;
        int pageSize = request.PageSize > 0
            ? Math.Min(request.PageSize, GetUserSessionsQuery.MaxPageSize)
            : GetUserSessionsQuery.DefaultPageSize;

        SessionPage sessions = await _sessionService.GetPageAsync(
            request.UserId,
            page,
            pageSize,
            cancellationToken);

        return new GetUserSessionsResponse
        {
            Items = sessions.Items.Select(session => new UserSessionInfo
            {
                Id = session.SessionId,
                CreatedAt = session.CreatedAt,
                LastUsedAt = session.LastUsedAt,
                ExpiresAt = session.ExpiresAt,
                UserAgent = session.UserAgent,
                IpAddress = session.IpAddress,
                IsCurrent = request.CurrentSessionId.HasValue
                    && request.CurrentSessionId.Value == session.SessionId,
            }).ToList(),
            TotalCount = sessions.TotalCount,
            Page = sessions.Page,
            PageSize = sessions.PageSize,
            HasMore = sessions.HasMore,
        };
    }
}
