using System.Data;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Delobytes.App.Backend.Finance.Infrastructure.Persistence;

/// <summary>
/// Starts a repeatable-read, read-only PostgreSQL transaction on the scoped Finance context. A
/// transaction that is already active belongs to the caller and is left untouched.
/// </summary>
public sealed class FinanceReadSnapshot : IPnlReadSnapshot
{
    private readonly FinanceDbContext _context;

    /// <param name="context">Finance database context shared by the stores of the request.</param>
    public FinanceReadSnapshot(FinanceDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public async Task<IAsyncDisposable> BeginAsync(CancellationToken cancellationToken)
    {
        if (_context.Database.CurrentTransaction is not null)
        {
            return NoopScope.Instance;
        }

        IDbContextTransaction transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await _context.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);

        return new Scope(transaction);
    }

    private sealed class Scope : IAsyncDisposable
    {
        private readonly IDbContextTransaction _transaction;

        public Scope(IDbContextTransaction transaction)
        {
            _transaction = transaction;
        }

        public async ValueTask DisposeAsync()
        {
            await _transaction.RollbackAsync();
            await _transaction.DisposeAsync();
        }
    }

    private sealed class NoopScope : IAsyncDisposable
    {
        public static readonly NoopScope Instance = new();

        public ValueTask DisposeAsync()
        {
            return ValueTask.CompletedTask;
        }
    }
}
