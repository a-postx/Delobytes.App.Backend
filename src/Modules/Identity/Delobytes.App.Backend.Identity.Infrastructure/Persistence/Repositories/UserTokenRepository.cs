using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Identity.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of <see cref="IUserTokenRepository"/>.
/// </summary>
public class UserTokenRepository : IUserTokenRepository
{
    private readonly IdentityDbContext _context;

    /// <summary>
    /// Initializes a new instance of the <see cref="UserTokenRepository"/> class.
    /// </summary>
    /// <param name="context">Identity database context.</param>
    public UserTokenRepository(IdentityDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public Task<UserToken?> FindByHashAsync(string tokenHash, CancellationToken cancellationToken)
    {
        return _context.UserTokens
                .Include(t => t.User)
                .FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<UserToken>> GetActiveAsync(
        Guid userId,
        UserTokenPurpose purpose,
        CancellationToken cancellationToken)
    {
        return await _context.UserTokens
            .Where(t => t.UserId == userId && t.Purpose == purpose && t.ConsumedAt == null)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public void Add(UserToken token)
    {
        _context.UserTokens.Add(token);
    }

    /// <inheritdoc/>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        return _context.SaveChangesAsync(cancellationToken);
    }
}
