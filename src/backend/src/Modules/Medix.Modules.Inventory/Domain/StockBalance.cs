namespace Medix.Modules.Inventory.Domain;

/// <summary>Derived balance cache per (branch, batch) (inventory.stock_balances, local).</summary>
public sealed class StockBalance
{
    public Guid BranchId { get; set; }
    public Guid BatchId { get; set; }
    public Guid TenantId { get; set; }
    public Guid ProductId { get; set; }
    public int QtyBase { get; set; }
    public DateTimeOffset LastMovementAt { get; set; }
}
