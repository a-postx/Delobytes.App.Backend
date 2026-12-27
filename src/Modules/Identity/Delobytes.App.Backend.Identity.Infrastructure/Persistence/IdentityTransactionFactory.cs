using Delobytes.App.Backend.Identity.Application.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Delobytes.App.Backend.Identity.Infrastructure.Persistence;

/// <summary>
/// EF Core implementation of <see cref="IIdentityTransactionFactory"/>. Non-relational providers
/// used by tests have no transactions, so they receive a no-op transaction instead of an error.
/// </summary>
public class IdentityTransactionFactory : IIdentityTransactionFactory
{
    private readonly IdentityDbContext _context;

    /// <param name="context">Identity database context.</param>
    public IdentityTransactionFactory(IdentityDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public async Task<IIdentityTransaction> BeginAsync(CancellationToken cancellationToken)
    {
        if (!_context.Database.IsRelational())
        {
            return new NoOpIdentityTransaction();
        }

        IDbContextTransaction transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        return new IdentityTransaction(transaction);
    }

    private sealed class IdentityTransaction : IIdentityTransaction
    {
        private readonly IDbContextTransaction _transaction;

        public IdentityTransaction(IDbContextTransaction transaction)
        {
            _transaction = transaction;
        }

        public Task CommitAsync(CancellationToken cancellationToken)
        {
            return _transaction.CommitAsync(cancellationToken);
        }

        public async Task RollbackAsync(CancellationToken cancellationToken)
        {
            // A failure after commit is not a failed rollback: the catch block that calls this
            // must not mask the original exception with "transaction already completed".
            if (_transaction.GetDbTransaction().Connection is null)
            {
                return;
            }

            try
            {
                await _transaction.RollbackAsync(cancellationToken);
            }
            catch (InvalidOperationException)
            {
                // Already committed or already rolled back by the provider.
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _transaction.DisposeAsync();
        }
    }

    private sealed class NoOpIdentityTransaction : IIdentityTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task RollbackAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            return ValueTask.CompletedTask;
        }
    }
}
