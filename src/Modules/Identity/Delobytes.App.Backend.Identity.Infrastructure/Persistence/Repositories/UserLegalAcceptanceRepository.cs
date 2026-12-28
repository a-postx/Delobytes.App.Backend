using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;

namespace Delobytes.App.Backend.Identity.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of <see cref="IUserLegalAcceptanceRepository"/>.
/// </summary>
public class UserLegalAcceptanceRepository : IUserLegalAcceptanceRepository
{
    private readonly IdentityDbContext _context;

    public UserLegalAcceptanceRepository(IdentityDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public void Add(UserLegalAcceptance acceptance)
    {
        _context.UserLegalAcceptances.Add(acceptance);
    }
}
