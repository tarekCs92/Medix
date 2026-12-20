using Medix.SharedKernel;

namespace Medix.Modules.Customers.Domain;

/// <summary>Pharmacy customer master record (customers.customers). Sync class: shared.</summary>
public sealed class Customer : TenantEntity
{
    public required string Code { get; set; }
    public required string Name { get; set; }
    public string? Phone { get; set; }
    public string? Phone2 { get; set; }
    public string? Address { get; set; }
    public bool AllowCredit { get; set; }
    public decimal? CreditLimit { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;

    public static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();
}
