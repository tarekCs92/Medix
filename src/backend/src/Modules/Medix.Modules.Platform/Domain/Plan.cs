using Medix.SharedKernel;

namespace Medix.Modules.Platform.Domain;

/// <summary>Subscription plan (platform.plans). Sync class: platform (Cloud → Edge).</summary>
public sealed class Plan : Entity, IAuditable, ISyncable
{
    public required string Code { get; set; }
    public required string NameAr { get; set; }
    public string? NameEn { get; set; }
    public int? MaxBranches { get; set; }
    public string Features { get; set; } = "{}";
    public decimal MonthlyPricePerBranch { get; set; }
    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
    public Guid? OriginNodeId { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public static string NormalizeCode(string code) => code.Trim().ToLowerInvariant();
}
