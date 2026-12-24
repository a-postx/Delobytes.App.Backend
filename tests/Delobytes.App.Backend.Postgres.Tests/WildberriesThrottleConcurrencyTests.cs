using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Infrastructure.Persistence;
using Delobytes.App.Backend.Integrations.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Postgres.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Delobytes.App.Backend.Postgres.Tests;

/// <summary>
/// Concurrent first calls for one (key, method) pair all see no row and race to insert. The
/// repository serializes them with a transaction-scoped advisory lock, which neither EF InMemory
/// nor SQLite supports; the unit suite only exercises a fake repository with a plain lock.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class WildberriesThrottleConcurrencyTests : PostgresTestBase
{
    private const int Concurrency = 8;

    public WildberriesThrottleConcurrencyTests(PostgresFixture fixture)
        : base(fixture)
    {
    }

    [Fact]
    public async Task MutateAsync_ConcurrentFirstUse_CreatesOneRowAndSerializesUpdates()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        const string keyFingerprint = "fingerprint-1";
        const string method = "supplier/orders";
        DateTimeOffset now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

        TaskCompletionSource<bool> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<Task<int>> tasks = new();

        for (int index = 0; index < Concurrency; index++)
        {
            tasks.Add(Task.Run(async () =>
            {
                await gate.Task;
                Guid? tenantId = Guid.NewGuid();
                await using IntegrationsDbContext context = PostgresContextFactory.Integrations(ConnectionString, tenantId);
                WildberriesMethodThrottleRepository repository = new(context);

                return await repository.MutateAsync(
                    keyFingerprint,
                    method,
                    () => new WildberriesMethodThrottle
                    {
                        Id = Guid.NewGuid(),
                        NextRequestAllowedAt = now,
                        LastRequestAt = now,
                    },
                    throttle =>
                    {
                        throttle.SuccessStreak += 1;
                        throttle.LastStatusCode = 200;
                        throttle.NextRequestAllowedAt = now.AddSeconds(throttle.SuccessStreak);
                        throttle.LastRequestAt = now.AddSeconds(throttle.SuccessStreak);
                        return throttle.SuccessStreak;
                    },
                    CancellationToken.None);
            }));
        }

        gate.SetResult(true);

        int[] results = await Task.WhenAll(tasks);

        results.OrderBy(value => value).Should().Equal(Enumerable.Range(1, Concurrency));

        await using IntegrationsDbContext verify = PostgresContextFactory.Integrations(ConnectionString, Guid.NewGuid());
        List<WildberriesMethodThrottle> rows = await verify.WildberriesMethodThrottles
            .AsNoTracking()
            .Where(t => t.KeyFingerprint == keyFingerprint && t.Method == method)
            .ToListAsync(cancellationToken);

        rows.Should().ContainSingle();
        rows[0].SuccessStreak.Should().Be(Concurrency);
        rows[0].LastStatusCode.Should().Be(200);
        rows[0].NextRequestAllowedAt.Should().Be(now.AddSeconds(Concurrency));
    }
}
