using System;
using Delobytes.App.Backend.Identity.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Delobytes.App.Backend.Tests.Domain;

public class UserTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    private static User BuildUser(
        bool emailConfirmed = false,
        DateTimeOffset? emailConfirmedAt = null,
        DateTimeOffset? createdAt = null)
        => new User
        {
            Id = Guid.NewGuid(),
            Email = "User@Example.com",
            NormalizedEmail = "user@example.com",
            ExternalId = "user@example.com",
            IdentityProvider = "Local",
            PasswordHash = "old-hash",
            CreatedAt = createdAt ?? Now.AddDays(-1),
            IsActive = true,
            EmailConfirmed = emailConfirmed,
            EmailConfirmedAt = emailConfirmedAt,
        };

    [Fact]
    public void ConfirmEmail_SetsFlagAndInstant()
    {
        User user = BuildUser();

        user.ConfirmEmail(Now);

        user.EmailConfirmed.Should().BeTrue();
        user.EmailConfirmedAt.Should().Be(Now);
    }

    [Fact]
    public void ConfirmEmail_SecondTime_KeepsFirstInstant()
    {
        DateTimeOffset first = Now.AddDays(-2);
        User user = BuildUser(emailConfirmed: true, emailConfirmedAt: first);

        user.ConfirmEmail(Now);

        user.EmailConfirmed.Should().BeTrue();
        user.EmailConfirmedAt.Should().Be(first);
    }

    [Fact]
    public void IsConfirmationExpired_ForConfirmedAccount_IsFalse()
    {
        User user = BuildUser(emailConfirmed: true, createdAt: Now.AddDays(-365));

        user.IsConfirmationExpired(Now, TimeSpan.FromDays(7)).Should().BeFalse();
    }

    [Fact]
    public void IsConfirmationExpired_InsideGrace_IsFalse()
    {
        User user = BuildUser(createdAt: Now.AddDays(-6));

        user.IsConfirmationExpired(Now, TimeSpan.FromDays(7)).Should().BeFalse();
    }

    [Fact]
    public void IsConfirmationExpired_AtGraceBoundary_IsTrue()
    {
        User user = BuildUser(createdAt: Now.AddDays(-7));

        user.IsConfirmationExpired(Now, TimeSpan.FromDays(7)).Should().BeTrue();
    }

    [Fact]
    public void IsConfirmationExpired_AfterGrace_IsTrue()
    {
        User user = BuildUser(createdAt: Now.AddDays(-8));

        user.IsConfirmationExpired(Now, TimeSpan.FromDays(7)).Should().BeTrue();
    }

    [Fact]
    public void HasEmail_ComparesIgnoringCase()
    {
        User user = BuildUser();

        user.HasEmail("user@example.COM").Should().BeTrue();
        user.HasEmail("other@example.com").Should().BeFalse();
    }

    [Fact]
    public void SetPassword_ReplacesHashAndRevokesEarlierSessions()
    {
        User user = BuildUser();

        user.SetPassword("new-hash", Now);

        user.PasswordHash.Should().Be("new-hash");
        user.TokensValidAfter.Should().Be(Now);
    }
}
