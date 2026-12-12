using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.App.Backend.Identity.Infrastructure.Services;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Identity.TaxProfiles;

/// <summary>
/// Tests for TenantSettingsProvider, the seam other modules use to read a tenant's
/// currency, time zone and tax profile.
///
/// The date handed to the repository must be the tenant's local date. Anything else
/// shifts period boundaries by up to a day for every tenant east or west of Greenwich.
/// </summary>
public class TenantSettingsProviderTests
{
    private readonly Mock<ITenantRepository> _tenantRepositoryMock;
    private readonly Mock<ITenantTaxProfileRepository> _taxProfileRepositoryMock;
    private readonly Mock<ITenantContext> _tenantContextMock;
    private readonly TenantSettingsProvider _provider;

    public TenantSettingsProviderTests()
    {
        _tenantRepositoryMock = new Mock<ITenantRepository>();
        _taxProfileRepositoryMock = new Mock<ITenantTaxProfileRepository>();
        _tenantContextMock = new Mock<ITenantContext>();

        _provider = new TenantSettingsProvider(
            _tenantRepositoryMock.Object,
            _taxProfileRepositoryMock.Object,
            _tenantContextMock.Object);
    }

    private static Tenant BuildTenant(Guid tenantId, string timeZone = "Europe/Moscow") => new Tenant
    {
        Id = tenantId,
        Name = "Tenant",
        CreatedAt = DateTimeOffset.UtcNow,
        IsActive = true,
        Currency = "RUB",
        TimeZone = timeZone,
    };

    private void SetCurrentTenant(Guid tenantId)
    {
        _tenantContextMock.SetupGet(context => context.TenantId).Returns(tenantId);
    }

    private void SetupTenant(Tenant tenant)
    {
        SetCurrentTenant(tenant.Id);

        _tenantRepositoryMock
            .Setup(r => r.FindByIdAsync(tenant.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(tenant);
    }

    // ── GetAccountingSettingsAsync ────────────────────────────────────────────

    [Fact]
    public async Task GetAccountingSettings_ReturnsCurrencyAndTimeZoneOfTheTenant()
    {
        // Arrange
        Guid tenantId = Guid.NewGuid();
        SetupTenant(BuildTenant(tenantId, "Asia/Vladivostok"));

        // Act
        TenantAccountingSettings settings =
            await _provider.GetAccountingSettingsAsync(CancellationToken.None);

        // Assert
        settings.Currency.Should().Be("RUB");
        settings.TimeZoneId.Should().Be("Asia/Vladivostok");
    }

    [Fact]
    public async Task GetAccountingSettings_TenantNotFound_Throws()
    {
        // Arrange
        Guid tenantId = Guid.NewGuid();
        SetCurrentTenant(tenantId);

        _tenantRepositoryMock
            .Setup(r => r.FindByIdAsync(tenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Tenant?)null);

        // Act
        Func<Task> act = () => _provider.GetAccountingSettingsAsync(CancellationToken.None);

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IdentityErrorCodes.TenantNotFound);
    }

    // ── GetTaxProfileHistoryAsync ─────────────────────────────────────────────

    [Fact]
    public async Task GetTaxProfileHistory_ReturnsEveryProfileOrderedByValidFrom()
    {
        // Arrange
        Guid tenantId = Guid.NewGuid();
        SetupTenant(BuildTenant(tenantId));

        _taxProfileRepositoryMock
            .Setup(r => r.GetByTenantAsync(tenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TenantTaxProfile>
            {
                BuildProfile(tenantId, new DateOnly(2026, 1, 1), 15m),
                BuildProfile(tenantId, new DateOnly(2025, 1, 1), 6m),
            });

        // Act
        IReadOnlyList<TenantTaxProfileSnapshot> history =
            await _provider.GetTaxProfileHistoryAsync(CancellationToken.None);

        // Assert
        // Reporters resolve a profile by binary search over this list, so the repository's
        // newest-first order must not leak out of the provider.
        history.Select(snapshot => snapshot.ValidFrom).Should().ContainInOrder(
            new DateOnly(2025, 1, 1),
            new DateOnly(2026, 1, 1));

        history[1].RatePercent.Should().Be(15m);
        history[1].Vat.Should().Be(VatType.TwentyTwo);
        history[1].Regime.Should().Be(TaxRegime.UsnIncome);
    }

    [Fact]
    public async Task GetTaxProfileHistory_NoProfiles_ReturnsEmptyList()
    {
        // Arrange
        Guid tenantId = Guid.NewGuid();
        SetupTenant(BuildTenant(tenantId));

        _taxProfileRepositoryMock
            .Setup(r => r.GetByTenantAsync(tenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TenantTaxProfile>());

        // Act
        IReadOnlyList<TenantTaxProfileSnapshot> history =
            await _provider.GetTaxProfileHistoryAsync(CancellationToken.None);

        // Assert
        history.Should().BeEmpty();
    }

    private static TenantTaxProfile BuildProfile(Guid tenantId, DateOnly validFrom, decimal ratePercent)
    {
        return new TenantTaxProfile
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Regime = TaxRegime.UsnIncome,
            RatePercent = ratePercent,
            Vat = VatType.TwentyTwo,
            ValidFrom = validFrom,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }
}
