using Delobytes.App.Backend.Notifications.Application.Interfaces;
using Delobytes.App.Backend.Notifications.Domain;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Notifications.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of <see cref="IEmailMessageRepository"/>.
/// </summary>
public class EmailMessageRepository : IEmailMessageRepository
{
    private readonly NotificationsDbContext _context;

    public EmailMessageRepository(NotificationsDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<EmailMessage>> ClaimBatchAsync(
        int batchSize,
        DateTimeOffset now,
        TimeSpan stuckTimeout,
        CancellationToken cancellationToken)
    {
        List<EmailMessage> batch = await BuildClaimQuery(now, stuckTimeout, batchSize)
            .ToListAsync(cancellationToken);

        foreach (EmailMessage message in batch)
        {
            message.Status = EmailMessageStatus.Sending;
            message.UpdatedAt = now;
            message.AttemptCount += 1;
        }

        // The claim is committed before the sender runs: a row that is being sent is already marked
        // Sending in the database, so a crash mid-batch leaves a reclaimable row instead of a silent
        // resend, and a second dispatcher instance skips rows locked by the claim query.
        await _context.SaveChangesAsync(cancellationToken);

        return batch;
    }

    /// <inheritdoc/>
    public Task<int> CountPendingAsync(CancellationToken cancellationToken)
    {
        return _context.EmailMessages.CountAsync(
            message => message.Status == EmailMessageStatus.Pending,
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        return _context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Builds the claim query: due <see cref="EmailMessageStatus.Pending"/> rows plus
    /// <see cref="EmailMessageStatus.Sending"/> rows stuck for longer than the timeout, locked with
    /// <c>FOR UPDATE SKIP LOCKED</c> so concurrent dispatchers never claim the same row.
    /// </summary>
    /// <param name="now">Current instant from the system clock.</param>
    /// <param name="stuckTimeout">How old a Sending row must be to be reclaimed.</param>
    /// <param name="batchSize">Maximum number of rows to claim.</param>
    /// <returns>The composable claim query.</returns>
    internal IQueryable<EmailMessage> BuildClaimQuery(
        DateTimeOffset now,
        TimeSpan stuckTimeout,
        int batchSize)
    {
        DateTimeOffset stuckBefore = now - stuckTimeout;

        return _context.EmailMessages
            .FromSqlInterpolated($"""
                SELECT * FROM notifications."EmailMessages"
                WHERE ("Status" = 'Pending' AND "NextAttemptAt" <= {now})
                   OR ("Status" = 'Sending' AND "UpdatedAt" < {stuckBefore})
                ORDER BY "NextAttemptAt"
                LIMIT {batchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .AsTracking();
    }
}
