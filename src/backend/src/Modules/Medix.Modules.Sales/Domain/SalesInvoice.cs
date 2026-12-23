using Medix.Modules.Treasury.Domain;
using Medix.SharedKernel;

namespace Medix.Modules.Sales.Domain;

/// <summary>Posted sales invoice (sales.sales_invoices). Written once, immutable. Sync class: branch.</summary>
public sealed class SalesInvoice : BranchEntity
{
    public required string Number { get; set; }
    public Guid ShiftId { get; set; }
    public Guid CashierId { get; set; }
    public Guid? CustomerId { get; set; }
    public string Source { get; set; } = SaleSources.Pos;
    public DateTimeOffset IssuedAt { get; set; }
    public decimal Subtotal { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal Rounding { get; set; }
    public decimal Total { get; set; }
    public decimal PaidTotal { get; set; }
    public decimal ChangeDue { get; set; }
    public string? Notes { get; set; }
    public int PrintedCount { get; set; }
    public string? EReceiptUuid { get; set; }
    public int LoyaltyPointsEarned { get; set; }
    public int LoyaltyPointsRedeemed { get; set; }

    /// <summary>Discount the redeemed points gave; already part of <see cref="DiscountTotal"/>.</summary>
    public decimal LoyaltyDiscount { get; set; }

    /// <summary>Sent by the screen once per checkout, so a double click or a retry cannot post twice. Local to the node.</summary>
    public Guid? ClientRequestId { get; set; }

    public ICollection<SalesInvoiceLine> Lines { get; set; } = [];
    public ICollection<SalePayment> Payments { get; set; } = [];
}

/// <summary>One batch-allocated line on a sales invoice (sales.sales_invoice_lines).</summary>
public sealed class SalesInvoiceLine : DocumentLineEntity
{
    public Guid InvoiceId { get; set; }
    public Guid ProductId { get; set; }
    public Guid BatchId { get; set; }
    public Guid UnitId { get; set; }
    public int UnitFactor { get; set; }
    public decimal Qty { get; set; }
    public int QtyBase { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxRate { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal LineTotal { get; set; }
    public decimal UnitCostBase { get; set; }
}

/// <summary>Append-only payment row for a sales invoice or return (sales.payments). Sync class: ledger.</summary>
public sealed class SalePayment : LedgerEntity
{
    public Guid? InvoiceId { get; set; }
    public Guid? ReturnId { get; set; }
    public required string Method { get; set; }
    public decimal Amount { get; set; }
    public string? Reference { get; set; }
    public Guid ShiftId { get; set; }
}

public static class SalePayments
{
    /// <summary>Payments as they stand now: once the courier hands over the money, only the real method is left.</summary>
    public static IReadOnlyList<SalePayment> Settled(IEnumerable<SalePayment> payments)
    {
        var rows = payments.OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).ToList();
        var onDelivery = rows.Where(p => p.Method == PaymentMethods.OnDelivery).ToList();
        if (onDelivery.Count < 2)
        {
            return rows;
        }

        decimal due = onDelivery.Sum(p => p.Amount);
        var settled = rows.Where(p => p.Method != PaymentMethods.OnDelivery).ToList();
        if (due > 0m)
        {
            settled.Add(new SalePayment { Id = onDelivery[0].Id, Method = PaymentMethods.OnDelivery, Amount = due });
        }

        return settled;
    }
}

public static class SaleSources
{
    public const string Pos = "pos";
    public const string OnlineOrder = "online_order";

    public static readonly string[] All = [Pos, OnlineOrder];
}
