using Delobytes.App.Backend.Billing.Application.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Delobytes.App.Backend.Billing.Infrastructure.Persistence;

/// <summary>
/// EF Core implementation of <see cref="IBillingTransactionFactory"/>. Non-relational providers
/// used by tests have no transactions, so they receive a no-op transaction instead of an error.
/// </summary>
public sealed class BillingTransactionFactory : IBillingTransactionFactory
{
    private readonly BillingDbContext _context;

    public BillingTransactionFactory(BillingDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public async Task<IBillingTransaction> BeginAsync(CancellationToken cancellationToken)
    {
        if (!_context.Database.IsRelational())
        {
            return new NoOpBillingTransaction();
        }

        IDbContextTransaction transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        return new BillingTransaction(transaction);
    }

    private sealed class BillingTransaction : IBillingTransaction
    {
        private readonly IDbContextTransaction _transaction;

        public BillingTransaction(IDbContextTransaction transaction)
        {
            _transaction = transaction;
        }

        public Task CommitAsync(CancellationToken cancellationToken)
        {
            return _transaction.CommitAsync(cancellationToken);
        }

        public async Task RollbackAsync(CancellationToken cancellationToken)
        {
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

    private sealed class NoOpBillingTransaction : IBillingTransaction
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
