using System;
using Delobytes.App.Backend.Identity.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Delobytes.App.Backend.Tests.Domain;

public class UserTokenTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    private static UserToken BuildToken(
        DateTimeOffset? expiresAt = null,
        DateTimeOffset? consumedAt = null,
        DateTimeOffset? createdAt = null,
        UserTokenPurpose purpose = UserTokenPurpose.EmailConfirmation)
        => new UserToken
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Purpose = purpose,
            TokenHash = "hash",
            CreatedAt = createdAt ?? Now.AddMinutes(-5),
            ExpiresAt = expiresAt ?? Now.AddHours(1),
            ConsumedAt = consumedAt,
        };

    [Fact]
    public void IsExpired_BeforeExpiry_IsFalse()
    {
        BuildToken(expiresAt: Now.AddSeconds(1)).IsExpired(Now).Should().BeFalse();
    }

    [Fact]
    public void IsExpired_AtExpiryInstant_IsTrue()
    {
        BuildToken(expiresAt: Now).IsExpired(Now).Should().BeTrue();
    }

    [Fact]
    public void IsConsumed_ReflectsConsumedAt()
    {
        BuildToken().IsConsumed.Should().BeFalse();
        BuildToken(consumedAt: Now).IsConsumed.Should().BeTrue();
    }

    [Fact]
    public void IsActive_IsFalseWhenConsumed()
    {
        BuildToken(consumedAt: Now).IsActive(Now).Should().BeFalse();
    }

    [Fact]
    public void IsActive_IsFalseWhenExpired()
    {
        BuildToken(expiresAt: Now.AddSeconds(-1)).IsActive(Now).Should().BeFalse();
    }

    [Fact]
    public void IsActive_IsTrueWhenNeitherConsumedNorExpired()
    {
        BuildToken().IsActive(Now).Should().BeTrue();
    }

    [Fact]
    public void IsFor_ComparesPurpose()
    {
        UserToken token = BuildToken(purpose: UserTokenPurpose.PasswordReset);

        token.IsFor(UserTokenPurpose.PasswordReset).Should().BeTrue();
        token.IsFor(UserTokenPurpose.EmailConfirmation).Should().BeFalse();
    }

    [Fact]
    public void WasIssuedWithin_InsideWindow_IsTrue()
    {
        BuildToken(createdAt: Now.AddSeconds(-59))
            .WasIssuedWithin(TimeSpan.FromMinutes(1), Now)
            .Should().BeTrue();
    }

    [Fact]
    public void WasIssuedWithin_AtWindowBoundary_IsFalse()
    {
        BuildToken(createdAt: Now.AddMinutes(-1))
            .WasIssuedWithin(TimeSpan.FromMinutes(1), Now)
            .Should().BeFalse();
    }

    [Fact]
    public void Consume_SetsConsumedAt()
    {
        UserToken token = BuildToken();

        token.Consume(Now);

        token.ConsumedAt.Should().Be(Now);
        token.IsConsumed.Should().BeTrue();
    }

    [Fact]
    public void Consume_SecondTime_ThrowsAndKeepsFirstInstant()
    {
        DateTimeOffset first = Now.AddMinutes(-1);
        UserToken token = BuildToken(consumedAt: first);

        Action act = () => token.Consume(Now);

        act.Should().Throw<InvalidOperationException>();
        token.ConsumedAt.Should().Be(first);
    }
}
