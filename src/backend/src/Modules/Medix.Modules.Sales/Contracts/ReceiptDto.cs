namespace Medix.Modules.Sales.Contracts;

public sealed record ReceiptLineDto(
    string ProductNameAr,
    string ProductNameEn,
    string UnitName,
    decimal Qty,
    decimal UnitPrice,
    decimal DiscountAmount,
    decimal LineTotal,
    DateOnly? ExpiryDate,
    string BatchNo);

public sealed record ReceiptPaymentDto(
    string Method,
    decimal Amount,
    string? Reference);

public sealed record ReceiptDto(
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
    IReadOnlyList<ReceiptLineDto> Lines,
    decimal Subtotal,
    decimal DiscountTotal,
    decimal TaxTotal,
    decimal Rounding,
    decimal Total,
    decimal PaidTotal,
    decimal ChangeDue,
    IReadOnlyList<ReceiptPaymentDto> Payments,
    string? ReceiptHeader,
    string? ReceiptFooter,
    string? Notes,
    int PrintedCount,
    string? CustomerName = null,
    int LoyaltyPointsEarned = 0,
    int LoyaltyPointsRedeemed = 0,
    decimal LoyaltyDiscount = 0m,
    int? LoyaltyBalance = null,
    ReceiptDeliveryDto? Delivery = null);

/// <summary>Address block of a delivery receipt. <c>AmountToCollect</c>: goods still unpaid plus the fee.</summary>
public sealed record ReceiptDeliveryDto(
    string? ContactName,
    string Phone,
    string Address,
    decimal Fee,
    decimal AmountToCollect,
    string? CourierName,
    string? Notes);
