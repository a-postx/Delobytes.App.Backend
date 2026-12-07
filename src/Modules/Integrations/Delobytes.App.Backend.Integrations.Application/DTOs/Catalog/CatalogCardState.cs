namespace Delobytes.App.Backend.Integrations.Application.DTOs.Catalog;

/// <summary>
/// State of a catalogue card, derived from the tenant's connection for the template.
/// </summary>
public enum CatalogCardState
{
    /// <summary>No connection exists: the card offers "Подключить".</summary>
    Available = 0,

    /// <summary>Credentials are validated, the Catalog.Channel row is on its way.</summary>
    Provisioning = 1,

    /// <summary>Synchronization is running.</summary>
    Connected = 2,

    /// <summary>Paused by the user; the key is kept, so resuming needs no re-entry.</summary>
    Inactive = 3,

    /// <summary>Provisioning gave up: the channel was never created.</summary>
    Failed = 4,

    /// <summary>
    /// The channel rejected the stored credentials. The channel and its history exist, and the
    /// card offers replacing the key rather than setting the marketplace up again.
    /// </summary>
    CredentialsRejected = 5
}
