using System.Security.Cryptography;
using System.Text;
using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Billing.Infrastructure.Persistence.Repositories;

/// <summary>
/// Generates monotonic invoice numbers. PostgreSQL serializes allocations for the same sequence
/// name with a transaction-scoped advisory lock and then increments the tracked EF entity; other
/// providers (tests) increment the row in the scoped context.
/// </summary>
public sealed class BillingSequenceStore : IBillingSequenceStore
{
    private readonly BillingDbContext _context;

    public BillingSequenceStore(BillingDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public async Task<long> NextAsync(string sequenceName, CancellationToken cancellationToken)
    {
        if (string.Equals(
                _context.Database.ProviderName,
                "Npgsql.EntityFrameworkCore.PostgreSQL",
                StringComparison.Ordinal))
        {
            if (_context.Database.CurrentTransaction is null)
            {
                throw new InvalidOperationException(
                    "Billing sequences can only be allocated inside an ambient transaction. " +
                    "Under autocommit PostgreSQL releases the advisory lock as soon as the statement returns.");
            }

            await LockSequenceAsync(sequenceName, cancellationToken);
        }

        BillingSequence? sequence = await _context.BillingSequences
            .FirstOrDefaultAsync(item => item.Name == sequenceName, cancellationToken);

        if (sequence is null)
        {
            sequence = new BillingSequence
            {
                Name = sequenceName,
                Value = 1,
            };
            _context.BillingSequences.Add(sequence);
        }
        else
        {
            sequence.Value += 1;
        }

        await _context.SaveChangesAsync(cancellationToken);
        return sequence.Value;
    }

    private async Task LockSequenceAsync(string sequenceName, CancellationToken cancellationToken)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"billing-sequence:{sequenceName}"));
        long lockKey = BitConverter.ToInt64(hash, 0);

        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock({lockKey})",
            cancellationToken);
    }
}
