using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Queries.TaxProfiles;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Identity.TaxProfiles;

/// <summary>
/// Tests for GetTenantTaxProfilesQueryHandler. The response carries the derived figures the
/// settings card used to compute itself: which version is effective today, which one is the
/// latest, the earliest date a new version may start, and which version may be deleted.
/// </summary>
public class GetTenantTaxProfilesQueryHandlerTests
{
    private static readonly DateOnly Today = new DateOnly(2026, 6, 15);

    private readonly Mock<ITenantTaxProfileRepository> _taxProfileRepositoryMock;
    private readonly Mock<ITenantTimeService> _tenantTimeServiceMock;
    private readonly GetTenantTaxProfilesQueryHandler _handler;

    public GetTenantTaxProfilesQueryHandlerTests()
    {
        _taxProfileRepositoryMock = new Mock<ITenantTaxProfileRepository>();
        _tenantTimeServiceMock = new Mock<ITenantTimeService>();

        _tenantTimeServiceMock
            .Setup(s => s.GetTodayAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Today);

        _handler = new GetTenantTaxProfilesQueryHandler(
            _taxProfileRepositoryMock.Object,
            _tenantTimeServiceMock.Object);
    }

    private static TenantTaxProfile BuildProfile(
        Guid tenantId,
        DateOnly validFrom,
        decimal ratePercent = 6m,
        VatType vat = VatType.None) => new TenantTaxProfile
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Regime = TaxRegime.UsnIncome,
            RatePercent = ratePercent,
            Vat = vat,
            ValidFrom = validFrom,
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedByUserId = Guid.NewGuid(),
        };

    private void SetupProfiles(Guid tenantId, params TenantTaxProfile[] profiles)
    {
        _taxProfileRepositoryMock
            .Setup(r => r.GetByTenantAsync(tenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(profiles);
    }

    private void SetupToday(DateOnly today)
    {
        _tenantTimeServiceMock
            .Setup(s => s.GetTodayAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(today);
    }

    [Fact]
    public async Task Handle_TenantWithoutProfiles_ReturnsEmptyListAndNoDerivedFields()
    {
        // Arrange
        // The absence of a tax profile is normal, so the list endpoint answers with an
        // empty collection rather than an error.
        Guid tenantId = Guid.NewGuid();
        SetupProfiles(tenantId);

        // Act
        GetTenantTaxProfilesResponse response = await _handler.Handle(
            new GetTenantTaxProfilesQuery { TenantId = tenantId },
            CancellationToken.None);

        // Assert
        Assert.Empty(response.Items);
        Assert.Null(response.ActiveId);
        Assert.Null(response.LatestId);
        Assert.Null(response.NextValidFrom);
        Assert.Null(response.DeletableId);
    }

    [Fact]
    public async Task Handle_ExistingProfiles_MapsEveryFieldOfEachVersion()
    {
        // Arrange
        Guid tenantId = Guid.NewGuid();
        TenantTaxProfile profile = BuildProfile(tenantId, new DateOnly(2026, 1, 1), 6m, VatType.Five);
        SetupProfiles(tenantId, profile);

        // Act
        GetTenantTaxProfilesResponse response = await _handler.Handle(
            new GetTenantTaxProfilesQuery { TenantId = tenantId },
            CancellationToken.None);

        // Assert
        TenantTaxProfileItem item = Assert.Single(response.Items);
        Assert.Equal(profile.Id, item.Id);
        Assert.Equal(TaxRegime.UsnIncome, item.Regime);
        Assert.Equal(6m, item.RatePercent);
        Assert.Equal(VatType.Five, item.Vat);
        Assert.Equal(new DateOnly(2026, 1, 1), item.ValidFrom);
        Assert.Equal(profile.CreatedAt, item.CreatedAt);
        Assert.Equal(profile.CreatedByUserId, item.CreatedByUserId);
    }

    [Fact]
    public async Task Handle_MultipleVersions_ReturnsNewestFirst()
    {
        // Arrange
        // The display order is part of the response: the client renders the rows as they arrive.
        Guid tenantId = Guid.NewGuid();
        TenantTaxProfile newest = BuildProfile(tenantId, new DateOnly(2026, 6, 1));
        TenantTaxProfile middle = BuildProfile(tenantId, new DateOnly(2026, 3, 1));
        TenantTaxProfile oldest = BuildProfile(tenantId, new DateOnly(2026, 1, 1));
        SetupProfiles(tenantId, middle, oldest, newest);

        // Act
        GetTenantTaxProfilesResponse response = await _handler.Handle(
            new GetTenantTaxProfilesQuery { TenantId = tenantId },
            CancellationToken.None);

        // Assert
        Assert.Equal(3, response.Items.Count);
        Assert.Equal(new DateOnly(2026, 6, 1), response.Items[0].ValidFrom);
        Assert.Equal(new DateOnly(2026, 3, 1), response.Items[1].ValidFrom);
        Assert.Equal(new DateOnly(2026, 1, 1), response.Items[2].ValidFrom);
    }

    [Fact]
    public async Task Handle_Query_LooksUpExactlyTheRequestedTenant()
    {
        // Arrange
        Guid tenantId = Guid.NewGuid();
        SetupProfiles(tenantId);

        // Act
        await _handler.Handle(new GetTenantTaxProfilesQuery { TenantId = tenantId }, CancellationToken.None);

        // Assert
        _taxProfileRepositoryMock.Verify(
            r => r.GetByTenantAsync(tenantId, It.IsAny<CancellationToken>()),
            Times.Once);
        _tenantTimeServiceMock.Verify(
            s => s.GetTodayAsync(tenantId, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_RateOfOneHundredPercent_SurvivesTheMappingToTheListItem()
    {
        // Arrange
        Guid tenantId = Guid.NewGuid();
        SetupProfiles(tenantId, BuildProfile(tenantId, new DateOnly(2026, 1, 1), 100m));

        // Act
        GetTenantTaxProfilesResponse response = await _handler.Handle(
            new GetTenantTaxProfilesQuery { TenantId = tenantId },
            CancellationToken.None);

        // Assert
        Assert.Equal(100m, Assert.Single(response.Items).RatePercent);
    }

    [Fact]
    public async Task Handle_VersionEffectiveToday_IsActiveAndNotDeletable()
    {
        // Arrange
        Guid tenantId = Guid.NewGuid();
        TenantTaxProfile old = BuildProfile(tenantId, new DateOnly(2026, 1, 1));
        TenantTaxProfile effectiveToday = BuildProfile(tenantId, Today);
        SetupProfiles(tenantId, effectiveToday, old);

        // Act
        GetTenantTaxProfilesResponse response = await _handler.Handle(
            new GetTenantTaxProfilesQuery { TenantId = tenantId },
            CancellationToken.None);

        // Assert
        Assert.Equal(effectiveToday.Id, response.ActiveId);
        Assert.Equal(effectiveToday.Id, response.LatestId);
        Assert.Equal(Today.AddDays(1), response.NextValidFrom);
        Assert.Null(response.DeletableId);
    }

    [Fact]
    public async Task Handle_ScheduledVersion_IsLatestAndDeletableWhileTheEarlierOneStaysActive()
    {
        // Arrange
        // A rate scheduled ahead of time does not take effect yet, so the earlier version stays
        // active. The scheduled one is still the latest, and removing it is exactly what the
        // delete endpoint allows.
        Guid tenantId = Guid.NewGuid();
        TenantTaxProfile old = BuildProfile(tenantId, new DateOnly(2026, 1, 1));
        TenantTaxProfile scheduled = BuildProfile(tenantId, new DateOnly(2026, 9, 1));
        SetupProfiles(tenantId, scheduled, old);

        // Act
        GetTenantTaxProfilesResponse response = await _handler.Handle(
            new GetTenantTaxProfilesQuery { TenantId = tenantId },
            CancellationToken.None);

        // Assert
        Assert.Equal(old.Id, response.ActiveId);
        Assert.Equal(scheduled.Id, response.LatestId);
        Assert.Equal(new DateOnly(2026, 9, 2), response.NextValidFrom);
        Assert.Equal(scheduled.Id, response.DeletableId);
    }

    [Fact]
    public async Task Handle_NoVersionEffectiveYet_ReportsNoActiveVersion()
    {
        // Arrange
        // Everything starts in the future: the card shows the rows but no «Текущий» badge.
        Guid tenantId = Guid.NewGuid();
        TenantTaxProfile scheduled = BuildProfile(tenantId, new DateOnly(2026, 9, 1));
        SetupProfiles(tenantId, scheduled);

        // Act
        GetTenantTaxProfilesResponse response = await _handler.Handle(
            new GetTenantTaxProfilesQuery { TenantId = tenantId },
            CancellationToken.None);

        // Assert
        Assert.Null(response.ActiveId);
        Assert.Equal(scheduled.Id, response.LatestId);
        Assert.Equal(scheduled.Id, response.DeletableId);
    }

    [Fact]
    public async Task Handle_LatestVersionAlreadyEffective_IsNotDeletable()
    {
        // Arrange: the newest version already applies, so the delete endpoint rejects it and the
        // list must not offer it.
        Guid tenantId = Guid.NewGuid();
        SetupToday(new DateOnly(2026, 7, 1));
        SetupProfiles(tenantId, BuildProfile(tenantId, new DateOnly(2026, 6, 1)));

        // Act
        GetTenantTaxProfilesResponse response = await _handler.Handle(
            new GetTenantTaxProfilesQuery { TenantId = tenantId },
            CancellationToken.None);

        // Assert
        Assert.Equal(response.LatestId, response.ActiveId);
        Assert.Null(response.DeletableId);
    }
}
