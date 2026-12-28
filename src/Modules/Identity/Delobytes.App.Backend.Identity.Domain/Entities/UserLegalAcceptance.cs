namespace Delobytes.App.Backend.Identity.Domain.Entities;

/// <summary>
/// Append-only record of the user accepting the offer and the privacy policy at registration.
/// Deliberately not tenant-scoped: the acceptance belongs to the user, not to a tenant.
/// </summary>
public class UserLegalAcceptance
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public string OfferVersion { get; set; } = default!;

    public string PrivacyPolicyVersion { get; set; } = default!;

    public DateTimeOffset AcceptedAt { get; set; }
}
