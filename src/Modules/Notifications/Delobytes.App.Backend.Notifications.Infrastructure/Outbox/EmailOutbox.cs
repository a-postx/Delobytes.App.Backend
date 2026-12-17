using System.Text.Json;
using Delobytes.App.Backend.Contracts.Notifications;
using Delobytes.App.Backend.Notifications.Domain;
using Delobytes.App.Backend.Notifications.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Notifications.Infrastructure.Outbox;

/// <summary>
/// Writes an outbox row and saves its own context. A duplicate <c>DedupeKey</c> is treated as
/// success, not an error, so callers can enqueue idempotently.
/// </summary>
public sealed class EmailOutbox : IEmailOutbox
{
    private readonly NotificationsDbContext _context;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="EmailOutbox"/> class.
    /// </summary>
    public EmailOutbox(NotificationsDbContext context, TimeProvider timeProvider)
    {
        _context = context;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task EnqueueAsync(EmailRequest request, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();

        EmailMessage message = new EmailMessage
        {
            Id = Guid.NewGuid(),
            DedupeKey = request.DedupeKey,
            Purpose = request.Purpose,
            ToEmail = request.ToEmail,
            ToName = request.ToName,
            TemplateData = Serialize(request.Data),
            Status = EmailMessageStatus.Pending,
            AttemptCount = 0,
            NextAttemptAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };

        _context.EmailMessages.Add(message);

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (IsUniqueViolation(ex))
        {
            // A concurrent or repeated enqueue with the same DedupeKey is idempotent.
            _context.Entry(message).State = EntityState.Detached;
        }
    }

    private static JsonDocument Serialize(IReadOnlyDictionary<string, string> data)
    {
        return JsonDocument.Parse(JsonSerializer.Serialize(data));
    }

    private static bool IsUniqueViolation(Exception exception)
    {
        // EF wraps the provider exception, and a multi-statement batch can nest it deeper, so the
        // whole chain is walked rather than checking only the immediate InnerException.
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
            {
                return true;
            }
        }

        return false;
    }
}
