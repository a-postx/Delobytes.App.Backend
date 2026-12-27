using Delobytes.App.Backend.Billing.Domain;

namespace Delobytes.App.Backend.Billing.Application.Options;

/// <summary>
/// Configuration of the plan catalog, legacy plan, invoice documents and back-office access.
/// </summary>
public class BillingOptions
{
    public BillingPlanSeedOptions FreePlan { get; set; } = CreateDefaultFreePlan();

    public BillingPlanSeedOptions LegacyPlan { get; set; } = CreateDefaultLegacyPlan();

    public int BackfillTenantPageSize { get; set; } = 200;

    public int InvoicePaymentTermDays { get; set; } = 7;

    public string InvoiceNumberPrefix { get; set; } = "СЧ";

    /// <summary>
    /// Gets or sets the secret key for back-office billing endpoints. An empty value disables them.
    /// Populated from Lockbox secrets in production.
    /// </summary>
    public string? BackOfficeApiKey { get; set; }

    public BillingSellerOptions Seller { get; set; } = new BillingSellerOptions();

    public List<BillingPlanSeedOptions> PaidPlans { get; set; } = CreateDefaultPaidPlans();

    private static BillingPlanSeedOptions CreateDefaultFreePlan()
    {
        return new BillingPlanSeedOptions
        {
            Code = PlanCodes.Free,
            Name = "Бесплатный",
            Description = "Ограниченный доступ для начинающих продавцов.",
            IsPublic = true,
            Price = 0m,
            Currency = "RUB",
            BillingPeriodMonths = 1,
            MaxConnections = 1,
            MaxUsers = 1,
            MaxSkus = 10,
            MaxOrdersPerPeriod = 200,
            MaxBackgroundJobsParallelism = 1,
        };
    }

    private static BillingPlanSeedOptions CreateDefaultLegacyPlan()
    {
        return new BillingPlanSeedOptions
        {
            Code = PlanCodes.Legacy,
            Name = "Legacy",
            Description = "Условия, действовавшие до внедрения тарифов.",
            IsPublic = false,
            Price = 0m,
            Currency = "RUB",
            BillingPeriodMonths = 1,
            MaxConnections = null,
            MaxUsers = null,
            MaxSkus = null,
            MaxOrdersPerPeriod = null,
            MaxBackgroundJobsParallelism = 1,
        };
    }

    private static List<BillingPlanSeedOptions> CreateDefaultPaidPlans()
    {
        return new List<BillingPlanSeedOptions>
        {
            new BillingPlanSeedOptions
            {
                Code = "standard",
                Name = "Бизнес",
                Description = "Для растущей организации.",
                IsPublic = true,
                Price = 3500m,
                Currency = "RUB",
                BillingPeriodMonths = 1,
                MaxConnections = 2,
                MaxUsers = 2,
                MaxSkus = 100,
                MaxOrdersPerPeriod = 10000,
                MaxBackgroundJobsParallelism = 1,
            },
        };
    }
}

/// <summary>
/// Seller details printed on invoices and acts.
/// </summary>
public class BillingSellerOptions
{
    public string LegalName { get; set; } = string.Empty;

    public string? LegalNameShort { get; set; }

    public string Inn { get; set; } = string.Empty;

    public string? Kpp { get; set; }

    public string? Ogrn { get; set; }

    public string? LegalAddress { get; set; }

    public string? ActualAddress { get; set; }

    public string? DirectorName { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public string? BankName { get; set; }

    public string? Bik { get; set; }

    public string? BankAccount { get; set; }

    public string? CorrespondentAccount { get; set; }

    public decimal VatRatePercent { get; set; }
}

/// <summary>
/// Seed definition of a plan.
/// </summary>
public class BillingPlanSeedOptions
{
    public string Code { get; set; } = default!;

    public string Name { get; set; } = default!;

    public string? Description { get; set; }

    public bool IsPublic { get; set; } = true;

    public decimal Price { get; set; }

    public string Currency { get; set; } = "RUB";

    public int BillingPeriodMonths { get; set; } = 1;

    public int? MaxConnections { get; set; }

    public int? MaxUsers { get; set; }

    public int? MaxSkus { get; set; }

    public int? MaxOrdersPerPeriod { get; set; }

    public int MaxBackgroundJobsParallelism { get; set; } = 1;
}
