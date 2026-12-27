using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Billing.Infrastructure.Persistence.Repositories;

/// <summary>
/// Generates monotonic invoice numbers. PostgreSQL uses an atomic upsert, which also works under
/// concurrency; other providers (tests) increment the row in the scoped context.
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
            return await _context.Database
                .SqlQuery<long>(
                    $"""
                    INSERT INTO billing."BillingSequences" ("Name", "Value")
                    VALUES ({sequenceName}, 1)
                    ON CONFLICT ("Name") DO UPDATE
                    SET "Value" = billing."BillingSequences"."Value" + 1
                    RETURNING "Value"
                    """)
                .SingleAsync(cancellationToken);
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
}
