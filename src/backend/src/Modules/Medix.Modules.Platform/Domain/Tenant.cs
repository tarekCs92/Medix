using Medix.SharedKernel;

namespace Medix.Modules.Platform.Domain;

/// <summary>A pharmacy or chain subscribed to Medix (platform.tenants).</summary>
public sealed class Tenant : Entity, IAuditable, ISyncable
{
    public required string Slug { get; set; }
    public required string NameAr { get; set; }
    public string? NameEn { get; set; }
    public string? LegalName { get; set; }
    public string? TaxRegNo { get; set; }
    public string? CommercialRegNo { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? LogoUrl { get; set; }
    public string Status { get; set; } = TenantStatus.Trial;

    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
    public Guid? OriginNodeId { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public static class TenantStatus
{
    public const string Trial = "trial";
    public const string Active = "active";
    public const string Suspended = "suspended";
    public const string Cancelled = "cancelled";

    public static readonly string[] All = [Trial, Active, Suspended, Cancelled];

    /// <summary>Tenants whose staff may sign in.</summary>
    public static bool CanSignIn(string status) => status is Trial or Active;
}
