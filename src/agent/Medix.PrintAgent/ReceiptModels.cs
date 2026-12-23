namespace Medix.PrintAgent;

public sealed record ReceiptLinePayload(
    string ProductNameAr,
    string ProductNameEn,
    string UnitName,
    decimal Qty,
    decimal UnitPrice,
    decimal DiscountAmount,
    decimal LineTotal,
    string? ExpiryDate,
    string BatchNo);

public sealed record ReceiptPaymentPayload(
    string Method,
    decimal Amount,
    string? Reference);

public sealed record ReceiptPayload(
    Guid InvoiceId,
    string Number,
    DateTimeOffset IssuedAt,
    string PharmacyNameAr,
    string? PharmacyNameEn,
    string BranchName,
    string BranchCode,
    string? BranchAddress,
    string? BranchPhone,
    string CashierName,
    IReadOnlyList<ReceiptLinePayload> Lines,
    decimal Subtotal,
    decimal DiscountTotal,
    decimal TaxTotal,
    decimal Rounding,
    decimal Total,
    decimal PaidTotal,
    decimal ChangeDue,
    IReadOnlyList<ReceiptPaymentPayload> Payments,
    string? ReceiptHeader,
    string? ReceiptFooter,
    string? Notes,
    int PrintedCount,
    string? CustomerName = null,
    int LoyaltyPointsEarned = 0,
    int LoyaltyPointsRedeemed = 0,
    decimal LoyaltyDiscount = 0m,
    int? LoyaltyBalance = null,
    ReceiptDeliveryPayload? Delivery = null);

public sealed record ReceiptDeliveryPayload(
    string? ContactName,
    string Phone,
    string Address,
    decimal Fee,
    decimal AmountToCollect,
    string? CourierName,
    string? Notes);

public sealed record PrintReceiptJob(string? PrinterName, ReceiptPayload Receipt);
public sealed record OpenDrawerJob(string? PrinterName);

public sealed record LabelPayload(string PharmacyName, string ProductName, decimal? Price, string? Code, int Copies);
public sealed record PrintLabelsJob(string? PrinterName, int WidthMm, int HeightMm, IReadOnlyList<LabelPayload> Labels);
