using Delobytes.App.Backend.Billing.Domain;
using Delobytes.App.Backend.Contracts.Tenancy;
using FluentAssertions;

namespace Delobytes.App.Backend.Tests.Application.Billing;

/// <summary>
/// Tests for effective subscription status resolution and persistence formatting.
/// </summary>
public sealed class SubscriptionStatusResolverTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Resolve_ActivePeriodNotEnded_ReturnsActive()
    {
        TenantSubscriptionStatus status = SubscriptionStatusResolver.Resolve(
            nameof(TenantSubscriptionStatus.Active),
            periodEnd: Now.AddDays(1),
            Now);

        status.Should().Be(TenantSubscriptionStatus.Active);
    }

    [Fact]
    public void Resolve_ActiveWithoutPeriodEnd_StaysActiveIndefinitely()
    {
        TenantSubscriptionStatus status = SubscriptionStatusResolver.Resolve(
            nameof(TenantSubscriptionStatus.Active),
            periodEnd: null,
            Now);

        status.Should().Be(TenantSubscriptionStatus.Active);
    }

    [Fact]
    public void Resolve_ActivePeriodEnded_ReturnsExpired()
    {
        TenantSubscriptionStatus status = SubscriptionStatusResolver.Resolve(
            nameof(TenantSubscriptionStatus.Active),
            periodEnd: Now,
            Now);

        status.Should().Be(TenantSubscriptionStatus.Expired);
    }

    [Fact]
    public void Resolve_SuspendedWithActiveDates_StaysSuspended()
    {
        TenantSubscriptionStatus status = SubscriptionStatusResolver.Resolve(
            nameof(TenantSubscriptionStatus.Suspended),
            periodEnd: Now.AddDays(5),
            Now);

        status.Should().Be(TenantSubscriptionStatus.Suspended);
    }

    [Fact]
    public void Resolve_UnknownStoredStatus_ReturnsSuspended()
    {
        TenantSubscriptionStatus status = SubscriptionStatusResolver.Resolve(
            "SomethingElse",
            periodEnd: null,
            Now);

        status.Should().Be(TenantSubscriptionStatus.Suspended);
    }

    [Fact]
    public void ToStorage_ExpiredIsStoredAsActiveBecauseDatesOwnExpiry()
    {
        SubscriptionStatusResolver.ToStorage(TenantSubscriptionStatus.Expired)
            .Should().Be(nameof(TenantSubscriptionStatus.Active));
        SubscriptionStatusResolver.ToStorage(TenantSubscriptionStatus.Active)
            .Should().Be(nameof(TenantSubscriptionStatus.Active));
        SubscriptionStatusResolver.ToStorage(TenantSubscriptionStatus.Suspended)
            .Should().Be(nameof(TenantSubscriptionStatus.Suspended));
    }
}
