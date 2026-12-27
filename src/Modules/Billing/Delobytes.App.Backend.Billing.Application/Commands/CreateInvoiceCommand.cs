using System.Text.Json;
using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Application.Options;
using Delobytes.App.Backend.Billing.Contracts.Errors;
using Delobytes.App.Backend.Billing.Domain;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Tenancy;
using MediatR;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Billing.Application.Commands;

/// <summary>
/// Creates a bank-transfer invoice for a purchasable plan.
/// </summary>
public class CreateInvoiceCommand : IRequest<InvoiceResponse>, IRequireRole
{
    public string PlanCode { get; set; } = default!;

    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Administrator };
}

/// <summary>
/// Handles <see cref="CreateInvoiceCommand"/>.
/// </summary>
public class CreateInvoiceCommandHandler : IRequestHandler<CreateInvoiceCommand, InvoiceResponse>
{
    private readonly ITenantContext _tenantContext;
    private readonly IUserContext _userContext;
    private readonly IPlanRepository _planRepository;
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly IBillingAuditRepository _auditRepository;
    private readonly IBillingSequenceStore _sequenceStore;
    private readonly IBillingTransactionFactory _transactionFactory;
    private readonly ITenantBillingProfileProvider _billingProfileProvider;
    private readonly BillingOptions _options;
    private readonly TimeProvider _timeProvider;

    public CreateInvoiceCommandHandler(
        ITenantContext tenantContext,
        IUserContext userContext,
        IPlanRepository planRepository,
        IInvoiceRepository invoiceRepository,
        IBillingAuditRepository auditRepository,
        IBillingSequenceStore sequenceStore,
        IBillingTransactionFactory transactionFactory,
        ITenantBillingProfileProvider billingProfileProvider,
        IOptions<BillingOptions> options,
        TimeProvider timeProvider)
    {
        _tenantContext = tenantContext;
        _userContext = userContext;
        _planRepository = planRepository;
        _invoiceRepository = invoiceRepository;
        _auditRepository = auditRepository;
        _sequenceStore = sequenceStore;
        _transactionFactory = transactionFactory;
        _billingProfileProvider = billingProfileProvider;
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<InvoiceResponse> Handle(CreateInvoiceCommand request, CancellationToken cancellationToken)
    {
        Guid tenantId = _tenantContext.TenantId
            ?? throw new UnauthorizedAccessException("Пользователь не аутентифицирован.");

        Plan? plan = await _planRepository.FindByCodeAsync(request.PlanCode, cancellationToken);

        if (plan is null)
        {
            throw new AppException(BillingErrorCodes.PlanNotFound);
        }

        if (!plan.IsPublic || plan.Price <= 0)
        {
            throw new AppException(BillingErrorCodes.PlanNotPurchasable);
        }

        TenantBillingProfile? profile = await _billingProfileProvider.GetAsync(tenantId, cancellationToken);

        if (profile is null
            || string.IsNullOrWhiteSpace(profile.LegalName)
            || string.IsNullOrWhiteSpace(profile.Inn))
        {
            throw new AppException(BillingErrorCodes.BuyerRequisitesIncomplete);
        }

        Invoice? openInvoice = await _invoiceRepository.FindOpenByTenantAsync(tenantId, cancellationToken);

        if (openInvoice is not null)
        {
            throw new AppException(BillingErrorCodes.InvoiceOpenExists);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateTimeOffset dueAt = now.AddDays(_options.InvoicePaymentTermDays);
        int periodMonths = plan.BillingPeriodMonths > 0 ? plan.BillingPeriodMonths : 1;
        decimal amount = plan.Price;
        decimal vatAmount = CalculateVat(amount, _options.Seller.VatRatePercent);

        BillingPartySnapshot buyerSnapshot = new BillingPartySnapshot
        {
            LegalName = profile.LegalName,
            LegalNameShort = profile.LegalNameShort,
            Inn = profile.Inn,
            Kpp = profile.Kpp,
            Ogrn = profile.Ogrn,
            LegalAddress = profile.LegalAddress,
            ActualAddress = profile.ActualAddress,
            DirectorName = profile.DirectorName,
            Phone = profile.Phone,
            Email = profile.Email,
            BankName = profile.BankName,
            Bik = profile.Bik,
            BankAccount = profile.BankAccount,
            CorrespondentAccount = profile.CorrespondentAccount,
        };

        BillingPartySnapshot sellerSnapshot = new BillingPartySnapshot
        {
            LegalName = _options.Seller.LegalName,
            LegalNameShort = _options.Seller.LegalNameShort,
            Inn = _options.Seller.Inn,
            Kpp = _options.Seller.Kpp,
            Ogrn = _options.Seller.Ogrn,
            LegalAddress = _options.Seller.LegalAddress,
            ActualAddress = _options.Seller.ActualAddress,
            DirectorName = _options.Seller.DirectorName,
            Phone = _options.Seller.Phone,
            Email = _options.Seller.Email,
            BankName = _options.Seller.BankName,
            Bik = _options.Seller.Bik,
            BankAccount = _options.Seller.BankAccount,
            CorrespondentAccount = _options.Seller.CorrespondentAccount,
        };

        await using IBillingTransaction transaction = await _transactionFactory.BeginAsync(cancellationToken);

        try
        {
            long sequenceValue = await _sequenceStore.NextAsync($"invoice-{now:yyyy}", cancellationToken);
            string number = $"{_options.InvoiceNumberPrefix}-{now:yyyy}-{sequenceValue:D5}";

            Invoice invoice = new Invoice
            {
                Id = EntityId.New(),
                TenantId = tenantId,
                PlanId = plan.Id,
                Number = number,
                Status = InvoiceStatuses.Issued,
                PlanCode = plan.Code,
                PlanName = plan.Name,
                PeriodMonths = periodMonths,
                UnitPrice = plan.Price,
                Amount = amount,
                VatRatePercent = _options.Seller.VatRatePercent,
                VatAmount = vatAmount,
                Currency = plan.Currency,
                BuyerSnapshotJson = JsonSerializer.Serialize(buyerSnapshot),
                SellerSnapshotJson = JsonSerializer.Serialize(sellerSnapshot),
                IssuedAt = now,
                DueAt = dueAt,
                CreatedAt = now,
                UpdatedAt = now,
            };

            _invoiceRepository.Add(invoice);
            _auditRepository.Add(new BillingAuditLog
            {
                Id = EntityId.New(),
                TenantId = tenantId,
                OccurredAt = now,
                ActorType = "TenantUser",
                Actor = _userContext.UserId?.ToString() ?? "unknown",
                Action = "invoice.created",
                EntityType = "Invoice",
                EntityId = invoice.Id,
                Details = JsonSerializer.Serialize(new
                {
                    planCode = plan.Code,
                    amount,
                    vatAmount,
                    periodMonths,
                    number,
                }),
            });

            await _invoiceRepository.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return BillingResponseMapper.ToInvoiceResponse(invoice, now);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private static decimal CalculateVat(decimal amount, decimal vatRatePercent)
    {
        if (vatRatePercent <= 0)
        {
            return 0m;
        }

        decimal vat = amount * vatRatePercent / (100m + vatRatePercent);
        return Math.Round(vat, 2, MidpointRounding.AwayFromZero);
    }
}
