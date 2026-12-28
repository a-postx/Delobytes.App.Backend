using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Identity.Application.Errors;
using Delobytes.App.Backend.Identity.Application.Queries;
using Delobytes.Testing;
using FluentAssertions;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Identity.LegalEntity;

public class GetPlatformLegalInfoQueryHandlerTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

    private readonly Mock<IIssuerRequisitesProvider> _provider = new();
    private readonly GetPlatformLegalInfoQueryHandler _handler;

    public GetPlatformLegalInfoQueryHandlerTests()
    {
        _handler = new GetPlatformLegalInfoQueryHandler(_provider.Object, new FixedTimeProvider(Now));
    }

    private static IssuerRequisitesSnapshot BuildRequisites()
    {
        return new IssuerRequisitesSnapshot
        {
            Id = Guid.NewGuid(),
            LegalForm = IssuerLegalForm.IndividualEntrepreneur,
            LegalName = "ИП Якубин А.А.",
            Inn = "771234567859",
            Ogrnip = "304500116000157",
            LegalAddress = "Самара",
            BankName = "Банк",
            BankAccount = "40802810000000000002",
            Bik = "044525225",
            CorrespondentAccount = "30101810400000000225",
            VatRatePercent = 0m,
            ValidFrom = Now.AddDays(-1),
        };
    }

    [Fact]
    public async Task Handle_ActiveCompleteRequisites_ReturnsIssuerAndCurrentDocumentVersions()
    {
        _provider
            .Setup(provider => provider.GetActiveAsync(Now, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildRequisites());

        GetPlatformLegalInfoResponse response = await _handler.Handle(
            new GetPlatformLegalInfoQuery(),
            CancellationToken.None);

        response.LegalForm.Should().Be(IssuerLegalForm.IndividualEntrepreneur);
        response.LegalName.Should().Be("ИП Якубин А.А.");
        response.Inn.Should().Be("771234567859");
        response.Ogrnip.Should().Be("304500116000157");
        response.OfferVersion.Should().NotBeNullOrWhiteSpace();
        response.PrivacyPolicyVersion.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Handle_NoActiveRequisites_ThrowsPlatformLegalInfoUnavailable()
    {
        _provider
            .Setup(provider => provider.GetActiveAsync(Now, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IssuerRequisitesSnapshot?)null);

        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => _handler.Handle(new GetPlatformLegalInfoQuery(), CancellationToken.None));

        exception.Code.Should().Be(IdentityErrorCodes.PlatformLegalInfoUnavailable);
    }

}
