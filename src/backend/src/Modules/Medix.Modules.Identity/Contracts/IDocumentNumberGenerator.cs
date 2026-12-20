namespace Medix.Modules.Identity.Contracts;

public static class DocumentTypes
{
    public const string Sale = "sale";
    public const string SaleReturn = "sale_return";
    public const string Purchase = "purchase";
    public const string PurchaseReturn = "purchase_return";
    public const string Count = "count";
    public const string Adjustment = "adjustment";
    public const string Shift = "shift";
    public const string SupplierPayment = "supplier_payment";
    public const string CustomerPayment = "customer_payment";

    public static string PrefixFor(string docType) => docType switch
    {
        Sale => "S",
        SaleReturn => "R",
        Purchase => "P",
        PurchaseReturn => "PR",
        Count => "C",
        Adjustment => "ADJ",
        Shift => "SH",
        SupplierPayment => "SP",
        CustomerPayment => "CP",
        _ => throw new ArgumentException($"Unknown document type '{docType}'.", nameof(docType)),
    };
}

/// <summary>Generates offline-safe sequential branch document numbers: {branch_code}-{prefix}{yy}-{seq:000000}.</summary>
public interface IDocumentNumberGenerator
{
    Task<string> NextNumberAsync(Guid branchId, string docType, DateTimeOffset occurredAt, CancellationToken cancellationToken);
}
