using Medix.SharedKernel;

namespace Medix.Modules.Platform.Domain;

/// <summary>A tenant's subscription to a plan (platform.subscriptions). Cloud only.</summary>
public sealed class Subscription : Entity, IAuditable
{
    public Guid TenantId { get; set; }
    public Guid PlanId { get; set; }
    public string Status { get; set; } = SubscriptionStatus.Trial;
    public DateTimeOffset? TrialEndsAt { get; set; }
    public DateTimeOffset CurrentPeriodStart { get; set; }
    public DateTimeOffset CurrentPeriodEnd { get; set; }
    public int BranchesCount { get; set; } = 1;

    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }

    public Tenant? Tenant { get; set; }
    public Plan? Plan { get; set; }
}

public static class SubscriptionStatus
{
    public const string Trial = "trial";
    public const string Active = "active";
    public const string PastDue = "past_due";
    public const string Cancelled = "cancelled";

    public static readonly string[] All = [Trial, Active, PastDue, Cancelled];
}
