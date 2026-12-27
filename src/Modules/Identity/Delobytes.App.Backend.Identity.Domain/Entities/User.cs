namespace Delobytes.App.Backend.Identity.Domain.Entities;

/// <summary>
/// Represents a user in the system.
/// User is not tied to a specific tenant (no fixed TenantId).
/// User can belong to multiple tenants via TenantMembership.
/// </summary>
public class User
{
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the external identity provider identifier (Yandex ID or local email).
    /// </summary>
    public string ExternalId { get; set; } = default!;

    /// <summary>
    /// Gets or sets the identity provider type (e.g., "YandexID", "Local").
    /// </summary>
    public string IdentityProvider { get; set; } = default!;

    public string Email { get; set; } = default!;

    /// <summary>
    /// Gets or sets the canonical email used for lookups and uniqueness.
    /// </summary>
    public string NormalizedEmail { get; set; } = default!;

    public string? DisplayName { get; set; }

    /// <summary>
    /// Gets or sets the password hash (only for local authentication).
    /// </summary>
    public string? PasswordHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// Gets or sets the date and time when the user last logged in.
    /// </summary>
    public DateTimeOffset? LastLoginAt { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the address was confirmed by its owner.
    /// Local accounts stay unconfirmed until the confirmation link is opened or a password
    /// reset proves mailbox control. OAuth accounts take the provider's verification result:
    /// Google's <c>email_verified</c>; Yandex ID exposes no verification flag and is treated
    /// as confirmed by product decision.
    /// </summary>
    public bool EmailConfirmed { get; set; }

    /// <summary>
    /// Gets or sets the instant the address was confirmed, if it was.
    /// </summary>
    public DateTimeOffset? EmailConfirmedAt { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the user account is active.
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>
    /// Gets or sets the instant before which issued tokens are no longer accepted.
    /// Set when the password changes so existing sessions stop working.
    /// </summary>
    public DateTimeOffset? TokensValidAfter { get; set; }

    /// <summary>
    /// Gets or sets the last active tenant identifier for this user.
    /// Used to restore the user's tenant context when they log in from any device.
    /// </summary>
    public Guid? LastActiveTenantId { get; set; }

    /// <summary>
    /// Gets the navigation property: tenant memberships.
    /// </summary>
    public ICollection<TenantMembership> Memberships { get; set; } = new List<TenantMembership>();

    /// <summary>
    /// Gets a value indicating whether the account can change its password.
    /// Only local accounts with a stored password hash can; external identities cannot.
    /// Single source of truth for both the UI flag and the change-password guard.
    /// </summary>
    public bool CanChangePassword
    {
        get
        {
            return string.Equals(IdentityProvider, "Local", StringComparison.Ordinal)
                && !string.IsNullOrEmpty(PasswordHash);
        }
    }

    /// <summary>
    /// Marks the address as confirmed. The first confirmation instant is kept, so a later
    /// password reset does not overwrite when the mailbox was actually proven.
    /// </summary>
    public void ConfirmEmail(DateTimeOffset now)
    {
        EmailConfirmed = true;
        EmailConfirmedAt ??= now;
    }

    /// <summary>
    /// Returns whether an unconfirmed address has passed its grace period and must block login.
    /// The grace length is a policy value and is supplied by the caller.
    /// </summary>
    /// <param name="now">Current instant.</param>
    /// <param name="grace">How long after registration an unconfirmed account may still log in.</param>
    /// <returns><see langword="true"/> when confirmation is already required.</returns>
    public bool IsConfirmationExpired(DateTimeOffset now, TimeSpan grace)
    {
        return !EmailConfirmed && now >= CreatedAt + grace;
    }

    /// <summary>
    /// Returns whether the account belongs to the given address, ignoring case.
    /// </summary>
    /// <param name="email">Address to compare.</param>
    /// <returns><see langword="true"/> when the addresses match.</returns>
    public bool HasEmail(string email)
    {
        return string.Equals(Email, email, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Selects the membership to open by default: the last active tenant when the user is still
    /// an active member of it, otherwise the first active membership.
    /// </summary>
    /// <param name="activeMemberships">Active memberships in active tenants.</param>
    /// <returns>The selected membership, or <see langword="null"/> when there are none.</returns>
    public TenantMembership? FindDefaultMembership(IReadOnlyList<TenantMembership> activeMemberships)
    {
        if (activeMemberships.Count == 0)
        {
            return null;
        }

        if (LastActiveTenantId.HasValue)
        {
            return activeMemberships.FirstOrDefault(membership => membership.TenantId == LastActiveTenantId.Value)
                ?? activeMemberships[0];
        }

        return activeMemberships[0];
    }

    /// <summary>
    /// Replaces the password hash and revokes every session issued before the change.
    /// The two assignments are kept together so a new caller cannot set one without the other.
    /// </summary>
    public void SetPassword(string passwordHash, DateTimeOffset now)
    {
        PasswordHash = passwordHash;
        TokensValidAfter = now;
    }
}
