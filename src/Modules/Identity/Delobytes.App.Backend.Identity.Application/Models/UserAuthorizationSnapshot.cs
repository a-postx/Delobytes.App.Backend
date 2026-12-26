using Delobytes.App.Backend.Contracts.Authorization;

namespace Delobytes.App.Backend.Identity.Application.Models;

/// <summary>
/// Snapshot of the user and tenant membership state needed to authorize a JWT.
/// </summary>
/// <param name="UserIsActive">Whether the user account is active.</param>
/// <param name="TokensValidAfter">Instant before which issued tokens are rejected, if any.</param>
/// <param name="MembershipIsActive">Whether an active membership exists for the token tenant.</param>
/// <param name="Role">Current role in that tenant, when the membership is active.</param>
/// <param name="TenantIsActive">Whether the token tenant is active.</param>
public sealed record UserAuthorizationSnapshot(
    bool UserIsActive,
    DateTimeOffset? TokensValidAfter,
    bool MembershipIsActive,
    Role? Role,
    bool TenantIsActive);
