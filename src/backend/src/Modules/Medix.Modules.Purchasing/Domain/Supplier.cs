using Medix.SharedKernel;

namespace Medix.Modules.Purchasing.Domain;

/// <summary>Supplier / distributor (purchasing.suppliers). Sync class: shared.</summary>
public sealed class Supplier : TenantEntity
{
    public required string Name { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public string? ContactPerson { get; set; }
    public string? TaxRegNo { get; set; }
    public int? PaymentTermsDays { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
}
