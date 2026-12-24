using Delobytes.App.Backend.Catalog.Application.Numbering;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Postgres.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;

namespace Delobytes.App.Backend.Postgres.Tests;

/// <summary>
/// Executes the real FOR UPDATE locking path of <see cref="NumberingSequenceStore"/> and
/// <see cref="NumberAllocator"/> against PostgreSQL. The unit suite replaces the store with a fake
/// and therefore cannot prove serialization, rollback behaviour or the ambient transaction guard.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class NumberingSequenceStoreTests : PostgresTestBase
{
    private static readonly Guid TenantId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    public NumberingSequenceStoreTests(PostgresFixture fixture)
        : base(fixture)
    {
    }

    [Fact]
    public async Task LockSequencesAsync_WithoutAmbientTransaction_Throws()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        (Guid schemeId, Guid sequenceId) = await SeedSchemeAsync(cancellationToken);

        await using CatalogDbContext context = PostgresContextFactory.Catalog(ConnectionString, TenantId);
        NumberingSequenceStore store = new(context);

        Func<Task> act = () => store.LockSequencesAsync(new[] { sequenceId }, cancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*ambient transaction*");

        schemeId.Should().NotBeEmpty();
    }

    [Fact]
    public async Task ConcurrentAllocations_SerializeAndIssueDistinctSequentialNumbers()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        (Guid schemeId, Guid sequenceId) = await SeedSchemeAsync(cancellationToken);

        Task<string> first = Task.Run(() => AllocateInOwnTransactionAsync(schemeId, commit: true));
        Task<string> second = Task.Run(() => AllocateInOwnTransactionAsync(schemeId, commit: true));

        string[] codes = await Task.WhenAll(first, second);

        codes.OrderBy(code => code, StringComparer.Ordinal).Should().Equal("P-000001", "P-000002");

        await using CatalogDbContext verify = PostgresContextFactory.Catalog(ConnectionString, TenantId);
        NumberingSequence sequence = await verify.NumberingSequences.SingleAsync(s => s.Id == sequenceId, cancellationToken);
        sequence.NextNumber.Should().Be(3);
    }

    [Fact]
    public async Task RolledBackAllocation_ReleasesLockAndReturnsTheSameNumber()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        (Guid schemeId, Guid sequenceId) = await SeedSchemeAsync(cancellationToken);

        string rolledBack = await AllocateInOwnTransactionAsync(schemeId, commit: false);
        string next = await AllocateInOwnTransactionAsync(schemeId, commit: true);

        rolledBack.Should().Be("P-000001");
        next.Should().Be("P-000001");

        await using CatalogDbContext verify = PostgresContextFactory.Catalog(ConnectionString, TenantId);
        NumberingSequence sequence = await verify.NumberingSequences.SingleAsync(s => s.Id == sequenceId, cancellationToken);
        sequence.NextNumber.Should().Be(2);
    }

    private async Task<string> AllocateInOwnTransactionAsync(Guid schemeId, bool commit)
    {
        CancellationToken cancellationToken = CancellationToken.None;

        await using CatalogDbContext context = PostgresContextFactory.Catalog(ConnectionString, TenantId);
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        NumberAllocator allocator = new(new NumberingSequenceStore(context), new NumberingSchemeValidator());
        string code = await allocator.AllocateAsync(schemeId, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);

        if (commit)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        else
        {
            await transaction.RollbackAsync(cancellationToken);
        }

        return code;
    }

    private async Task<(Guid SchemeId, Guid SequenceId)> SeedSchemeAsync(CancellationToken cancellationToken)
    {
        NumberingSequence sequence = new()
        {
            Id = Guid.NewGuid(),
            Name = "Product code",
            StartNumber = 1,
            NextNumber = 1,
            Step = 1,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        NumberingScheme scheme = new()
        {
            Id = Guid.NewGuid(),
            Code = "PRODUCT",
            Name = "Product code",
            EntityKind = NumberingEntityKind.Product,
            IsDefault = true,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        scheme.Segments.Add(new NumberingSegment
        {
            Id = Guid.NewGuid(),
            SchemeId = scheme.Id,
            Order = 1,
            Type = NumberingSegmentType.Constant,
            ConstantValue = "P-",
        });

        scheme.Segments.Add(new NumberingSegment
        {
            Id = Guid.NewGuid(),
            SchemeId = scheme.Id,
            Order = 2,
            Type = NumberingSegmentType.AutoNumber,
            NumberingSequenceId = sequence.Id,
            Length = 6,
        });

        await using CatalogDbContext context = PostgresContextFactory.Catalog(ConnectionString, TenantId);
        context.NumberingSequences.Add(sequence);
        context.NumberingSchemes.Add(scheme);
        await context.SaveChangesAsync(cancellationToken);

        return (scheme.Id, sequence.Id);
    }
}
