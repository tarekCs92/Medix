using Medix.SharedKernel;

namespace Medix.Modules.Inventory.Domain;

/// <summary>Append-only stock ledger (inventory.stock_movements). Sync class: ledger.</summary>
public sealed class StockMovement : LedgerEntity
{
    public Guid ProductId { get; set; }
    public Guid BatchId { get; set; }
    public int QtyBase { get; set; }
    public required string MovementType { get; set; }
    public required string DocType { get; set; }
    public Guid DocId { get; set; }
    public Guid? DocLineId { get; set; }
    public decimal UnitCostBase { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string? Note { get; set; }
}

public static class StockMovementTypes
{
    public const string Opening = "opening";
    public const string Purchase = "purchase";
    public const string PurchaseReturn = "purchase_return";
    public const string Sale = "sale";
    public const string SaleReturn = "sale_return";
    public const string Adjustment = "adjustment";
    public const string Count = "count";
    public const string TransferOut = "transfer_out";
    public const string TransferIn = "transfer_in";

    public static readonly string[] All =
    [
        Opening, Purchase, PurchaseReturn, Sale, SaleReturn,
        Adjustment, Count, TransferOut, TransferIn,
    ];
}
