namespace Delobytes.App.Backend.Billing.Domain;

/// <summary>
/// Origin of a tenant plan assignment.
/// </summary>
public static class PlanAssignmentSources
{
    public const string Default = "Default";
    public const string Legacy = "Legacy";
    public const string Paid = "Paid";
}
