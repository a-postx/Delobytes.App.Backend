using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Commands.TaxProfiles;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Queries;
using Delobytes.App.Backend.Identity.Application.Queries.TaxProfiles;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Delobytes.App.Backend.Identity.Api.Controllers;

/// <summary>
/// Endpoint for tenant management operations.
/// </summary>
[ApiController]
[Route("api/tenant")]
[Authorize]
public class TenantController : TenantApiControllerBase
{
    private readonly IMediator _mediator;

    /// <param name="mediator">Mediator instance.</param>
    /// <param name="userContext">Current user context.</param>
    /// <param name="tenantContext">Current tenant context.</param>
    public TenantController(
        IMediator mediator,
        IUserContext userContext,
        ITenantContext tenantContext)
        : base(userContext, tenantContext)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Returns legal entity settings for the current tenant.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Legal entity settings.</returns>
    [HttpGet("legal-entity")]
    public async Task<ActionResult<GetTenantLegalEntityResponse>> GetTenantLegalEntity(CancellationToken cancellationToken)
    {
        Guid tenantId = CurrentTenantId;

        GetTenantLegalEntityResponse response = await _mediator.Send(
            new GetTenantLegalEntityQuery
            {
                TenantId = tenantId,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Updates legal entity settings for the current tenant. Requires Administrator role.
    /// </summary>
    /// <param name="request">Update legal entity request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Updated legal entity settings.</returns>
    [HttpPatch("legal-entity")]
    public async Task<ActionResult<UpdateTenantLegalEntityResponse>> UpdateTenantLegalEntity(
        [FromBody] UpdateTenantLegalEntityRequest request,
        CancellationToken cancellationToken)
    {
        Guid tenantId = CurrentTenantId;

        UpdateTenantLegalEntityResponse response = await _mediator.Send(
            new UpdateTenantLegalEntityCommand
            {
                TenantId = tenantId,
                LegalName = request.LegalName,
                Inn = request.Inn,
                Kpp = request.Kpp,
                Ogrn = request.Ogrn,
                Ogrnip = request.Ogrnip,
                LegalAddress = request.LegalAddress,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Updates the name of the current tenant.
    /// </summary>
    /// <param name="request">Update tenant name request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Updated tenant information.</returns>
    [HttpPatch("name")]
    public async Task<ActionResult<UpdateTenantNameResponse>> UpdateTenantName(
        [FromBody] UpdateTenantNameRequest request,
        CancellationToken cancellationToken)
    {
        Guid tenantId = CurrentTenantId;

        UpdateTenantNameResponse response = await _mediator.Send(
            new UpdateTenantNameCommand
            {
                TenantId = tenantId,
                Name = request.Name,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Updates tenant settings that are not part of the legal entity details. Requires Administrator role.
    /// </summary>
    /// <param name="request">Update tenant settings request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Updated tenant settings.</returns>
    [HttpPatch("settings")]
    public async Task<ActionResult<UpdateTenantSettingsResponse>> UpdateTenantSettings(
        [FromBody] UpdateTenantSettingsRequest request,
        CancellationToken cancellationToken)
    {
        Guid tenantId = CurrentTenantId;

        UpdateTenantSettingsResponse response = await _mediator.Send(
            new UpdateTenantSettingsCommand
            {
                TenantId = tenantId,
                TimeZone = request.TimeZone,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Switch to another tenant that the user is a member of.
    /// </summary>
    /// <param name="request">Switch tenant request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>New JWT token with updated tenant context.</returns>
    [HttpPost("switch")]
    public async Task<ActionResult<SwitchTenantResponse>> SwitchTenant(
        [FromBody] SwitchTenantRequest request,
        CancellationToken cancellationToken)
    {
        Guid userId = CurrentUserId;
        Guid? sessionId = CurrentSessionId;

        SwitchTenantResponse response = await _mediator.Send(
            new SwitchTenantCommand
            {
                UserId = userId,
                TargetTenantId = request.TargetTenantId,
                SessionId = sessionId,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Create a new tenant for the authenticated user without switching the current session to it.
    /// </summary>
    /// <param name="request">Create tenant request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Created tenant information without JWT token.</returns>
    [HttpPost("create")]
    public async Task<ActionResult<CreateTenantForUserResponse>> CreateTenantForUser(
        [FromBody] CreateTenantForUserRequest request,
        CancellationToken cancellationToken)
    {
        Guid userId = CurrentUserId;

        Guid? currentTenantId = CurrentTenantIdOrNull;

        CreateTenantResponse response = await _mediator.Send(
            new CreateTenantCommand
            {
                UserId = userId,
                TenantName = request.TenantName,
                CurrentTenantId = currentTenantId,
            },
            cancellationToken);

        return Ok(new CreateTenantForUserResponse
        {
            TenantId = response.TenantId,
            TenantName = request.TenantName,
        });
    }

    /// <summary>
    /// Creates an invitation to join the current tenant.
    /// </summary>
    /// <param name="request">Create invitation request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Created invitation information.</returns>
    [HttpPost("invitations")]
    public async Task<ActionResult<CreateInvitationResponse>> CreateInvitation(
        [FromBody] CreateInvitationRequestDto request,
        CancellationToken cancellationToken)
    {
        Guid userId = CurrentUserId;
        Guid tenantId = CurrentTenantId;

        CreateInvitationResponse response = await _mediator.Send(
            new CreateInvitationCommand
            {
                TenantId = tenantId,
                Email = request.Email,
                Role = request.Role,
                InvitedByUserId = userId,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Accepts an invitation to join a tenant.
    /// </summary>
    /// <param name="request">Accept invitation request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Tenant information and new JWT token.</returns>
    [HttpPost("invitations/accept")]
    public async Task<ActionResult<AcceptInvitationResponse>> AcceptInvitation(
        [FromBody] AcceptInvitationRequestDto request,
        CancellationToken cancellationToken)
    {
        Guid userId = CurrentUserId;
        Guid? sessionId = CurrentSessionId;

        AcceptInvitationResponse response = await _mediator.Send(
            new AcceptInvitationCommand
            {
                Token = request.Token,
                UserId = userId,
                SessionId = sessionId,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Revokes an invitation.
    /// </summary>
    /// <param name="invitationId">Invitation identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Success status.</returns>
    [HttpDelete("invitations/{invitationId}")]
    public async Task<ActionResult<RevokeInvitationResponse>> RevokeInvitation(
        Guid invitationId,
        CancellationToken cancellationToken)
    {
        Guid userId = CurrentUserId;
        Guid tenantId = CurrentTenantId;

        RevokeInvitationResponse response = await _mediator.Send(
            new RevokeInvitationCommand
            {
                InvitationId = invitationId,
                TenantId = tenantId,
                RevokedByUserId = userId,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Returns all members and pending invitations for the current tenant.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>List of members and pending invitations.</returns>
    [HttpGet("members")]
    public async Task<ActionResult<GetTenantMembersResponse>> GetTenantMembers(CancellationToken cancellationToken)
    {
        Guid userId = CurrentUserId;
        Guid tenantId = CurrentTenantId;

        GetTenantMembersResponse response = await _mediator.Send(
            new GetTenantMembersQuery
            {
                TenantId = tenantId,
                RequestedByUserId = userId,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Updates a member's role within the current tenant.
    /// </summary>
    /// <param name="userId">User identifier.</param>
    /// <param name="request">Update role request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Updated membership information.</returns>
    [HttpPatch("members/{userId}/role")]
    public async Task<ActionResult<UpdateMembershipRoleResponse>> UpdateMemberRole(
        Guid userId,
        [FromBody] UpdateMemberRoleRequestDto request,
        CancellationToken cancellationToken)
    {
        Guid updaterId = CurrentUserId;
        Guid tenantId = CurrentTenantId;

        UpdateMembershipRoleResponse response = await _mediator.Send(
            new UpdateMembershipRoleCommand
            {
                TenantId = tenantId,
                TargetUserId = userId,
                NewRole = request.Role,
                UpdatedByUserId = updaterId,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Removes a member from the current tenant.
    /// </summary>
    /// <param name="userId">User identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Success status.</returns>
    [HttpDelete("members/{userId}")]
    public async Task<ActionResult<RemoveTenantMemberResponse>> RemoveMember(
        Guid userId,
        CancellationToken cancellationToken)
    {
        Guid removerId = CurrentUserId;
        Guid tenantId = CurrentTenantId;

        RemoveTenantMemberResponse response = await _mediator.Send(
            new RemoveTenantMemberCommand
            {
                TenantId = tenantId,
                TargetUserId = userId,
                RemovedByUserId = removerId,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Returns all versions of the current tenant tax profile, newest first.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>List of tax profile versions.</returns>
    [HttpGet("tax-profiles")]
    public async Task<ActionResult<GetTenantTaxProfilesResponse>> GetTaxProfiles(CancellationToken cancellationToken)
    {
        Guid tenantId = CurrentTenantId;

        GetTenantTaxProfilesResponse response = await _mediator.Send(
            new GetTenantTaxProfilesQuery
            {
                TenantId = tenantId,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Returns the tax profile effective at the given moment (defaults to now).
    /// The absence of any profile is a normal state for a new tenant, so it is
    /// reported as found = false with 200 rather than 404.
    /// </summary>
    /// <param name="at">Moment the profile is looked up for.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Active tax profile, or found = false.</returns>
    [HttpGet("tax-profiles/active")]
    public async Task<ActionResult<GetActiveTenantTaxProfileResponse>> GetActiveTaxProfile(
        [FromQuery] DateTimeOffset? at,
        CancellationToken cancellationToken)
    {
        Guid tenantId = CurrentTenantId;

        GetActiveTenantTaxProfileResponse response = await _mediator.Send(
            new GetActiveTenantTaxProfileQuery
            {
                TenantId = tenantId,
                At = at,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Creates a new version of the current tenant tax profile. Requires Administrator role.
    /// </summary>
    /// <param name="request">Create tax profile request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Created tax profile version.</returns>
    [HttpPost("tax-profiles")]
    public async Task<ActionResult<CreateTenantTaxProfileResponse>> CreateTaxProfile(
        [FromBody] CreateTenantTaxProfileRequest request,
        CancellationToken cancellationToken)
    {
        Guid tenantId = CurrentTenantId;

        CreateTenantTaxProfileResponse response = await _mediator.Send(
            new CreateTenantTaxProfileCommand
            {
                TenantId = tenantId,
                Regime = request.Regime,
                RatePercent = request.RatePercent,
                Vat = request.Vat,
                ValidFrom = request.ValidFrom,
            },
            cancellationToken);

        if (response.Conflict)
        {
            return Conflict(ErrorResponse.FromCode(IdentityErrorCodes.TenantTaxProfileConflict));
        }

        return CreatedAtAction(nameof(GetTaxProfiles), null, response);
    }

    /// <summary>
    /// Deletes the latest version of the current tenant tax profile. Requires Administrator role.
    /// Earlier versions cannot be deleted: that would retroactively change closed periods.
    /// </summary>
    /// <param name="id">Tax profile version identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Success status.</returns>
    [HttpDelete("tax-profiles/{id}")]
    public async Task<ActionResult<DeleteTenantTaxProfileResponse>> DeleteTaxProfile(
        Guid id,
        CancellationToken cancellationToken)
    {
        Guid tenantId = CurrentTenantId;

        DeleteTenantTaxProfileResponse response = await _mediator.Send(
            new DeleteTenantTaxProfileCommand
            {
                TenantId = tenantId,
                Id = id,
            },
            cancellationToken);

        return Ok(response);
    }
}

/// <summary>
/// Request model for creating a new version of the tenant tax profile.
/// </summary>
public class CreateTenantTaxProfileRequest
{
    /// <summary>
    /// Gets or sets the tax regime.
    /// </summary>
    public TaxRegime Regime { get; set; }

    /// <summary>
    /// Gets or sets the tax rate in percent (0-100).
    /// </summary>
    public decimal RatePercent { get; set; }

    /// <summary>
    /// Gets or sets the VAT mode.
    /// </summary>
    public VatType Vat { get; set; }

    /// <summary>
    /// Gets or sets the date the version takes effect (tenant-local calendar date).
    /// </summary>
    public DateOnly ValidFrom { get; set; }
}

/// <summary>
/// Request model for creating an invitation.
/// </summary>
public class CreateInvitationRequestDto
{
    /// <summary>
    /// Gets or sets the email address of the invitee.
    /// </summary>
    public string Email { get; set; } = default!;

    /// <summary>
    /// Gets or sets the role to assign.
    /// </summary>
    public Role Role { get; set; }
}

/// <summary>
/// Request model for accepting an invitation.
/// </summary>
public class AcceptInvitationRequestDto
{
    /// <summary>
    /// Gets or sets the invitation token.
    /// </summary>
    public string Token { get; set; } = default!;
}

/// <summary>
/// Request model for updating member role.
/// </summary>
public class UpdateMemberRoleRequestDto
{
    /// <summary>
    /// Gets or sets the new role.
    /// </summary>
    public Role Role { get; set; }
}

/// <summary>
/// Request model for updating tenant legal entity settings.
/// </summary>
public class UpdateTenantLegalEntityRequest
{
    public string? LegalName { get; set; }

    public string? Inn { get; set; }

    public string? Kpp { get; set; }

    public string? Ogrn { get; set; }

    public string? Ogrnip { get; set; }

    public string? LegalAddress { get; set; }
}

/// <summary>
/// Request model for updating tenant name.
/// </summary>
public class UpdateTenantNameRequest
{
    /// <summary>
    /// Gets or sets the new tenant name.
    /// </summary>
    public string Name { get; set; } = default!;
}

/// <summary>
/// Request model for updating tenant settings.
/// </summary>
public class UpdateTenantSettingsRequest
{
    /// <summary>
    /// Gets or sets the tenant time zone identifier (IANA, e.g. "Europe/Samara").
    /// </summary>
    public string TimeZone { get; set; } = default!;
}

/// <summary>
/// Request model for switching tenant.
/// </summary>
public class SwitchTenantRequest
{
    /// <summary>
    /// Gets or sets the target tenant identifier.
    /// </summary>
    public Guid TargetTenantId { get; set; }
}

/// <summary>
/// Request model for creating a new tenant for authenticated user.
/// </summary>
public class CreateTenantForUserRequest
{
    /// <summary>
    /// Gets or sets the tenant name.
    /// </summary>
    public string TenantName { get; set; } = default!;
}

/// <summary>
/// Response model for creating a new tenant for authenticated user.
/// </summary>
public class CreateTenantForUserResponse
{
    /// <summary>
    /// Gets or sets the created tenant identifier.
    /// </summary>
    public Guid TenantId { get; set; }

    /// <summary>
    /// Gets or sets the tenant name.
    /// </summary>
    public string TenantName { get; set; } = default!;
}
