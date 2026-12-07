namespace Delobytes.App.Backend.Integrations.Application.SalesChannels;

/// <summary>
/// Why a channel rejected the stored credentials. The distinction decides whether the connection can
/// keep running: an expired or invalid key makes every request fail, a missing role only breaks the
/// methods that need it.
/// </summary>
public enum ChannelAuthorizationFailure
{
    /// <summary>The credentials are not accepted (unknown reason).</summary>
    Unknown = 0,

    /// <summary>The channel reported that the API key has expired.</summary>
    Expired = 1,

    /// <summary>The key was revoked, is unknown, or does not match the seller identifier.</summary>
    Invalid = 2,

    /// <summary>The key is valid but has no role for the called method.</summary>
    RoleMissing = 3,

    /// <summary>The key is restricted to other IP addresses.</summary>
    IpRestricted = 4,
}
