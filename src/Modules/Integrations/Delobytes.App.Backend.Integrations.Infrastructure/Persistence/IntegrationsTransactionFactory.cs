using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Delobytes.App.Backend.Integrations.Infrastructure.Persistence;

/// <summary>
/// EF Core implementation of <see cref="IIntegrationsTransactionFactory"/>. Non-relational
/// providers used by tests have no transactions, so they receive a no-op transaction.
/// </summary>
public sealed class IntegrationsTransactionFactory : IIntegrationsTransactionFactory
{
    private readonly IntegrationsDbContext _context;

    public IntegrationsTransactionFactory(IntegrationsDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public async Task<IIntegrationsTransaction> BeginAsync(CancellationToken cancellationToken)
    {
        if (!_context.Database.IsRelational())
        {
            return new NoOpIntegrationsTransaction();
        }

        IDbContextTransaction transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        return new IntegrationsTransaction(transaction);
    }

    private sealed class IntegrationsTransaction : IIntegrationsTransaction
    {
        private readonly IDbContextTransaction _transaction;

        public IntegrationsTransaction(IDbContextTransaction transaction)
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

    private sealed class NoOpIntegrationsTransaction : IIntegrationsTransaction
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
