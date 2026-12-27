using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Queries;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Delobytes.App.Backend.Identity.Api.Controllers;

/// <summary>
/// Endpoint for retrieving information about the currently authenticated user.
/// </summary>
[ApiController]
[Route("api")]
[Authorize]
public class UserController : TenantApiControllerBase
{
    private readonly IMediator _mediator;

    /// <param name="mediator">Mediator instance.</param>
    /// <param name="userContext">Current user context.</param>
    /// <param name="tenantContext">Current tenant context.</param>
    public UserController(
        IMediator mediator,
        IUserContext userContext,
        ITenantContext tenantContext)
        : base(userContext, tenantContext)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Returns information about the current user and their active tenant.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Current user info including tenant name.</returns>
    [HttpGet("me")]
    public async Task<ActionResult<GetCurrentUserResponse>> GetMe(CancellationToken cancellationToken)
    {
        Guid userId = CurrentUserId;
        Guid tenantId = CurrentTenantId;

        GetCurrentUserResponse response = await _mediator.Send(
            new GetCurrentUserQuery { UserId = userId, TenantId = tenantId },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Returns the active sessions of the current user, one page at a time.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="page">One-based page number.</param>
    /// <param name="pageSize">Page size, at most 100.</param>
    /// <returns>Active sessions with the current session marked.</returns>
    [HttpGet("me/sessions")]
    public async Task<ActionResult<GetUserSessionsResponse>> GetSessions(
        CancellationToken cancellationToken,
        [FromQuery] int page = GetUserSessionsQuery.DefaultPage,
        [FromQuery] int pageSize = GetUserSessionsQuery.DefaultPageSize)
    {
        GetUserSessionsResponse response = await _mediator.Send(
            new GetUserSessionsQuery
            {
                UserId = CurrentUserId,
                CurrentSessionId = CurrentSessionId,
                Page = page,
                PageSize = pageSize,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Revokes one active session of the current user.
    /// </summary>
    /// <param name="sessionId">Session identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>No content on success.</returns>
    [HttpDelete("me/sessions/{sessionId}")]
    public async Task<IActionResult> RevokeSession(Guid sessionId, CancellationToken cancellationToken)
    {
        await _mediator.Send(
            new RevokeUserSessionCommand
            {
                UserId = CurrentUserId,
                SessionId = sessionId,
            },
            cancellationToken);

        return NoContent();
    }
}
