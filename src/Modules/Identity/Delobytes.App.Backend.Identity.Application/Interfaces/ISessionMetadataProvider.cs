using Delobytes.App.Backend.Identity.Application.Models;

namespace Delobytes.App.Backend.Identity.Application.Interfaces;

/// <summary>
/// Supplies client metadata of the current HTTP request when a session is issued.
/// </summary>
public interface ISessionMetadataProvider
{
    /// <summary>
    /// Returns the client metadata of the current request, or an empty value outside a request.
    /// </summary>
    public SessionMetadata GetCurrent();
}
