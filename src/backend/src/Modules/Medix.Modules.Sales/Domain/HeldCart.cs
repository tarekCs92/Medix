using Medix.SharedKernel;

namespace Medix.Modules.Sales.Domain;

/// <summary>Parked POS cart (sales.held_carts). Local per branch, not synced.</summary>
public sealed class HeldCart : TenantEntity
{
    public Guid BranchId { get; set; }
    public Guid UserId { get; set; }
    public required string Label { get; set; }
    public required string Payload { get; set; }
}
