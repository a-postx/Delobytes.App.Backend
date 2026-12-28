using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Identity.Application.Errors;
using Delobytes.App.Backend.Identity.Domain.Constants;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Queries;

/// <summary>
/// Returns the active issuer requisites and the current legal document versions for anonymous
/// consumers.
/// </summary>
public class GetPlatformLegalInfoQuery : IRequest<GetPlatformLegalInfoResponse>
{
}

public sealed class GetPlatformLegalInfoResponse
{
    public IssuerLegalForm LegalForm { get; init; }

    public string LegalName { get; init; } = string.Empty;

    public string? LegalNameShort { get; init; }

    public string Inn { get; init; } = string.Empty;

    public string? Kpp { get; init; }

    public string? Ogrn { get; init; }

    public string? Ogrnip { get; init; }

    public string LegalAddress { get; init; } = string.Empty;

    public string? ActualAddress { get; init; }

    public string? DirectorName { get; init; }

    public string? Phone { get; init; }

    public string? Email { get; init; }

    public string BankName { get; init; } = string.Empty;

    public string BankAccount { get; init; } = string.Empty;

    public string Bik { get; init; } = string.Empty;

    public string CorrespondentAccount { get; init; } = string.Empty;

    public decimal VatRatePercent { get; init; }

    public DateTimeOffset ValidFrom { get; init; }

    public string OfferVersion { get; init; } = LegalDocumentVersions.Offer;

    public string PrivacyPolicyVersion { get; init; } = LegalDocumentVersions.PrivacyPolicy;
}

public class GetPlatformLegalInfoQueryHandler : IRequestHandler<GetPlatformLegalInfoQuery, GetPlatformLegalInfoResponse>
{
    private readonly IIssuerRequisitesProvider _issuerRequisitesProvider;
    private readonly TimeProvider _timeProvider;

    public GetPlatformLegalInfoQueryHandler(
        IIssuerRequisitesProvider issuerRequisitesProvider,
        TimeProvider timeProvider)
    {
        _issuerRequisitesProvider = issuerRequisitesProvider;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<GetPlatformLegalInfoResponse> Handle(
        GetPlatformLegalInfoQuery request,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        IssuerRequisitesSnapshot? requisites =
            await _issuerRequisitesProvider.GetActiveAsync(now, cancellationToken);

        if (requisites is null)
        {
            throw new AppException(IdentityErrorCodes.PlatformLegalInfoUnavailable);
        }

        IssuerRequisitesSnapshot active = requisites;

        return new GetPlatformLegalInfoResponse
        {
            LegalForm = active.LegalForm,
            LegalName = active.LegalName,
            LegalNameShort = active.LegalNameShort,
            Inn = active.Inn,
            Kpp = active.Kpp,
            Ogrn = active.Ogrn,
            Ogrnip = active.Ogrnip,
            LegalAddress = active.LegalAddress!,
            ActualAddress = active.ActualAddress,
            DirectorName = active.DirectorName,
            Phone = active.Phone,
            Email = active.Email,
            BankName = active.BankName!,
            BankAccount = active.BankAccount!,
            Bik = active.Bik!,
            CorrespondentAccount = active.CorrespondentAccount!,
            VatRatePercent = active.VatRatePercent,
            ValidFrom = active.ValidFrom,
            OfferVersion = LegalDocumentVersions.Offer,
            PrivacyPolicyVersion = LegalDocumentVersions.PrivacyPolicy,
        };
    }
}
