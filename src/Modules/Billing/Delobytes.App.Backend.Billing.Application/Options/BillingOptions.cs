using Delobytes.App.Backend.Billing.Domain;

namespace Delobytes.App.Backend.Billing.Application.Options;

/// <summary>
/// Configuration of the plan catalog seeded during the entitlement foundation stage.
/// </summary>
public class BillingOptions
{
    public string DefaultPlanCode { get; set; } = PlanCodes.Default;

    public string DefaultPlanName { get; set; } = "Пробный";

    public string DefaultPlanDescription { get; set; } = "Полнофункциональный доступ на время пробного периода.";

    public int DefaultPlanMaxConnections { get; set; } = 100;

    public int DefaultPlanMaxUsers { get; set; } = 100;

    public int DefaultPlanMaxSkus { get; set; } = 100000;

    public int DefaultPlanMaxOrdersPerPeriod { get; set; } = 1000000;

    public int DefaultPlanMaxBackgroundJobsParallelism { get; set; } = 1;

    public string LegacyPlanCode { get; set; } = PlanCodes.Legacy;

    public string LegacyPlanName { get; set; } = "Legacy";

    public string LegacyPlanDescription { get; set; } = "Условия, действовавшие до внедрения тарифов.";

    public int LegacyPlanMaxBackgroundJobsParallelism { get; set; } = 1;

    public int BackfillTenantPageSize { get; set; } = 200;
}
