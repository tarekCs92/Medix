namespace Medix.Modules.Identity.Contracts;

public static class ActivityActions
{
    public const string SaleDiscount = "sale.discount";
    public const string SalePriceOverride = "sale.price_override";
    public const string SaleReturn = "sale.return";
    public const string SaleReturnNoInvoice = "sale.return_no_invoice";
    public const string SaleReturnOutsidePolicy = "sale.return_outside_policy";
    public const string CartCleared = "cart.cleared";
    public const string CartRestored = "cart.restored";
    public const string HeldCartDeleted = "cart.held_deleted";
    public const string DrawerOpened = "drawer.opened";
    public const string StockAdjusted = "stock.adjusted";
    public const string StockCounted = "stock.counted";
    public const string PriceChanged = "price.changed";
    public const string LoyaltyAdjusted = "loyalty.adjusted";
    public const string PinFailed = "approval.pin_failed";

    public static readonly string[] All =
    [
        SaleDiscount, SalePriceOverride, SaleReturn, SaleReturnNoInvoice, SaleReturnOutsidePolicy,
        CartCleared, CartRestored, HeldCartDeleted, DrawerOpened, StockAdjusted, StockCounted, PriceChanged,
        LoyaltyAdjusted, PinFailed,
    ];
}

public sealed record ActivityInput(
    Guid BranchId,
    string Action,
    decimal? Amount = null,
    string? DocType = null,
    Guid? DocId = null,
    string? DocNumber = null,
    string? Details = null,
    Guid? ApprovedBy = null);

/// <summary>Writes the owner's activity log. Inside a shared transaction the entry commits or rolls back with the action.</summary>
public interface IActivityLog
{
    Task RecordAsync(IReadOnlyList<ActivityInput> entries, CancellationToken cancellationToken);
}
