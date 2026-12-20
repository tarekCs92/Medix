using Medix.SharedKernel;

namespace Medix.Modules.Identity.Domain;

/// <summary>A pharmacy branch (identity.branches). Sync class: shared.</summary>
public sealed class Branch : TenantEntity
{
    public const string DefaultSettings = """{"nearExpiryDays":60,"priceRounding":0.25,"allowNegativeStock":false}""";

    public required string Code { get; set; }
    public required string Name { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? Area { get; set; }
    public string? Phone { get; set; }
    public decimal? Lat { get; set; }
    public decimal? Lng { get; set; }
    public string OperationMode { get; set; } = BranchOperationMode.Edge;
    public bool IsMain { get; set; }
    public bool IsActive { get; set; } = true;
    public string Settings { get; set; } = DefaultSettings;

    public static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();
}

public static class BranchOperationMode
{
    public const string Edge = "edge";
    public const string Cloud = "cloud";

    public static readonly string[] All = [Edge, Cloud];
}
