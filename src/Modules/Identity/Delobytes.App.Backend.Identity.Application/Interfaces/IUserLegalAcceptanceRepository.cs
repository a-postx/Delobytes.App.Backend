using Delobytes.App.Backend.Identity.Domain.Entities;

namespace Delobytes.App.Backend.Identity.Application.Interfaces;

/// <summary>
/// Persists append-only user legal acceptance records.
/// </summary>
public interface IUserLegalAcceptanceRepository
{
    /// <summary>
    /// Adds a legal acceptance record to the current unit of work.
    /// </summary>
    /// <param name="acceptance">Acceptance to add.</param>
    public void Add(UserLegalAcceptance acceptance);
}
