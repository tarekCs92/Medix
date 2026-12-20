namespace Medix.Modules.Inventory.Contracts;

public sealed record ReceivePurchaseLineInput(
    Guid LineId,
    Guid ProductId,
    string? BatchNo,
    DateOnly? ExpiryDate,
    decimal SellPrice,
    int PriceUnitFactor,
    int QtyBase,
    decimal UnitCostBase);

public sealed record ReceivePurchaseCommand(
    Guid BranchId,
    Guid PurchaseInvoiceId,
    string InvoiceNumber,
    DateTimeOffset OccurredAt,
    IReadOnlyList<ReceivePurchaseLineInput> Lines);

/// <summary>Public write contract for posting stock changes inside the caller's shared transaction.</summary>
public interface IInventoryPoster
{
    /// <summary>Creates/merges batches, appends purchase movements, updates balances. Returns LineId → BatchId.</summary>
    Task<IReadOnlyDictionary<Guid, Guid>> ReceivePurchaseAsync(
        ReceivePurchaseCommand command,
        CancellationToken cancellationToken);
}
