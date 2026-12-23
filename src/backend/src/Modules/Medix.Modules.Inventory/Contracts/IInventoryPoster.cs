using Medix.SharedKernel;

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

public sealed record DeductSaleLineInput(
    Guid RequestLineId,
    Guid ProductId,
    int QtyBase,
    Guid? PreferredBatchId = null);

public sealed record DeductSaleCommand(
    Guid BranchId,
    Guid SalesInvoiceId,
    string InvoiceNumber,
    DateTimeOffset OccurredAt,
    DateOnly BusinessDate,
    bool AllowNegativeStock,
    IReadOnlyList<DeductSaleLineInput> Lines);

public sealed record AllocatedSaleBatchLine(
    Guid RequestLineId,
    Guid ProductId,
    Guid BatchId,
    string BatchNo,
    DateOnly? ExpiryDate,
    int QtyBase,
    decimal SellPrice,
    int PriceUnitFactor,
    decimal UnitCostBase);

public sealed record PosBatchStockInfo(
    Guid BatchId,
    string BatchNo,
    DateOnly? ExpiryDate,
    decimal SellPrice,
    int PriceUnitFactor,
    int QtyBase,
    bool IsNearExpiry);

public sealed record PosProductStockSummary(
    Guid ProductId,
    int TotalSellableBase,
    decimal? FefoSellPrice,
    int? FefoPriceUnitFactor,
    DateOnly? NearestExpiry,
    bool HasNearExpiry,
    IReadOnlyList<PosBatchStockInfo> Batches);

public sealed record RestockSaleReturnLineInput(
    Guid ReturnLineId,
    Guid ProductId,
    Guid? BatchId,
    int QtyBase,
    decimal? UnitCostBase,
    decimal SellPrice,
    int PriceUnitFactor,
    bool Restock);

public sealed record BatchInfo(
    Guid BatchId,
    Guid ProductId,
    string BatchNo,
    DateOnly? ExpiryDate,
    decimal SellPrice,
    int PriceUnitFactor,
    decimal UnitCostBase);

public sealed record RestockSaleReturnCommand(
    Guid BranchId,
    Guid SalesReturnId,
    string ReturnNumber,
    DateTimeOffset OccurredAt,
    IReadOnlyList<RestockSaleReturnLineInput> Lines);

public sealed record DeductPurchaseReturnLineInput(
    Guid ReturnLineId,
    Guid ProductId,
    Guid BatchId,
    int QtyBase,
    decimal UnitCostBase);

public sealed record DeductPurchaseReturnCommand(
    Guid BranchId,
    Guid PurchaseReturnId,
    string ReturnNumber,
    DateTimeOffset OccurredAt,
    bool AllowNegativeStock,
    IReadOnlyList<DeductPurchaseReturnLineInput> Lines);

/// <summary>Public write/read contract for stock operations inside the caller's shared transaction.</summary>
public interface IInventoryPoster
{
    /// <summary>Creates/merges batches, appends purchase movements, updates balances. Returns LineId → BatchId.</summary>
    Task<IReadOnlyDictionary<Guid, Guid>> ReceivePurchaseAsync(
        ReceivePurchaseCommand command,
        CancellationToken cancellationToken);

    /// <summary>Allocates sellable non-expired batches using FEFO, appends negative sale movements, and updates balances.</summary>
    Task<Result<IReadOnlyList<AllocatedSaleBatchLine>>> DeductForSaleAsync(
        DeductSaleCommand command,
        CancellationToken cancellationToken);

    /// <summary>
    /// Restocks returned sale items (only lines with Restock=true). Returns ReturnLineId → BatchId.
    /// A line without a cost takes the cost of the batch it goes back to.
    /// </summary>
    Task<Result<IReadOnlyDictionary<Guid, Guid>>> RestockSaleReturnAsync(
        RestockSaleReturnCommand command,
        CancellationToken cancellationToken);

    /// <summary>Deducts supplier-returned items from explicit batches inside the caller's shared transaction.</summary>
    Task<Result> DeductPurchaseReturnAsync(
        DeductPurchaseReturnCommand command,
        CancellationToken cancellationToken);

    /// <summary>Batched read of sellable non-blocked, non-expired stock for POS search/cart.</summary>
    Task<IReadOnlyDictionary<Guid, PosProductStockSummary>> GetPosStockAsync(
        Guid branchId,
        IReadOnlyCollection<Guid> productIds,
        int nearExpiryDays,
        CancellationToken cancellationToken);

    /// <summary>Batch facts (number, expiry, price, cost) for documents that already point at a batch.</summary>
    Task<IReadOnlyDictionary<Guid, BatchInfo>> GetBatchInfoAsync(
        IReadOnlyCollection<Guid> batchIds,
        CancellationToken cancellationToken);

    /// <summary>Latest non-blocked batches of each product in the branch, sold out ones included (for returns).</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<BatchInfo>>> ListRecentBatchesAsync(
        Guid branchId,
        IReadOnlyCollection<Guid> productIds,
        int perProduct,
        CancellationToken cancellationToken);
}
