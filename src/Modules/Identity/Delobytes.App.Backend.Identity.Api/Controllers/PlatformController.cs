using Delobytes.App.Backend.Identity.Application.Queries;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Delobytes.App.Backend.Identity.Api.Controllers;

/// <summary>
/// Public platform endpoints that require no authentication.
/// </summary>
[ApiController]
[Route("api/platform")]
public class PlatformController : ControllerBase
{
    private readonly IMediator _mediator;

    public PlatformController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Returns the active issuer requisites and current legal document versions.
    /// </summary>
    [HttpGet("legal-info")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(GetPlatformLegalInfoResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<GetPlatformLegalInfoResponse>> GetLegalInfo(CancellationToken cancellationToken)
    {
        GetPlatformLegalInfoResponse response = await _mediator.Send(
            new GetPlatformLegalInfoQuery(),
            cancellationToken);

        return Ok(response);
    }
}
