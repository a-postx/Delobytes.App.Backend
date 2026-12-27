using Delobytes.App.Backend.Billing.Infrastructure.Persistence;
using Delobytes.App.Backend.Billing.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Contracts.Interfaces;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Billing;

/// <summary>
/// Tests for invoice number sequence generation on non-PostgreSQL test providers.
/// </summary>
public sealed class BillingSequenceStoreTests
{
    private static BillingDbContext CreateContext()
    {
        Mock<ITenantContext> tenantContext = new Mock<ITenantContext>();
        tenantContext.SetupGet(context => context.TenantId).Returns((Guid?)null);
        DbContextOptions<BillingDbContext> options = new DbContextOptionsBuilder<BillingDbContext>()
            .UseInMemoryDatabase("billing-sequence-" + Guid.NewGuid().ToString("N"))
            .Options;

        return new BillingDbContext(options, tenantContext.Object);
    }

    [Fact]
    public async Task NextAsync_NewSequence_StartsAtOneAndIncrements()
    {
        using BillingDbContext context = CreateContext();
        BillingSequenceStore store = new BillingSequenceStore(context);

        long first = await store.NextAsync("invoice-2026", CancellationToken.None);
        long second = await store.NextAsync("invoice-2026", CancellationToken.None);
        long other = await store.NextAsync("invoice-2027", CancellationToken.None);

        first.Should().Be(1);
        second.Should().Be(2);
        other.Should().Be(1);
    }

    [Fact]
    public async Task NextAsync_ExistingSequence_PersistsIncrement()
    {
        using BillingDbContext context = CreateContext();
        BillingSequenceStore store = new BillingSequenceStore(context);
        await store.NextAsync("invoice-2026", CancellationToken.None);

        long next = await store.NextAsync("invoice-2026", CancellationToken.None);
        long persisted = await context.BillingSequences
            .Where(item => item.Name == "invoice-2026")
            .Select(item => item.Value)
            .SingleAsync();

        next.Should().Be(2);
        persisted.Should().Be(2);
    }
}
