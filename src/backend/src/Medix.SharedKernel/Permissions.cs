namespace Medix.SharedKernel;

public sealed record PermissionDefinition(string Code, string NameAr, string GroupAr);

/// <summary>Permission codes (docs/database/identity.md). Roles grant these; endpoints require them.</summary>
public static class Permissions
{
    public const string CatalogView = "catalog.view";
    public const string CatalogManage = "catalog.manage";
    public const string PurchasingView = "purchasing.view";
    public const string PurchasingPost = "purchasing.post";
    public const string PurchasingReturn = "purchasing.return";
    public const string InventoryView = "inventory.view";
    public const string InventoryAdjust = "inventory.adjust";
    public const string InventoryCount = "inventory.count";
    public const string SalesSell = "sales.sell";
    public const string SalesDiscount = "sales.discount";
    public const string SalesPriceOverride = "sales.price_override";
    public const string SalesReturn = "sales.return";
    public const string SalesReturnNoInvoice = "sales.return_no_invoice";
    public const string CustomersManage = "customers.manage";
    public const string CustomersCredit = "customers.credit";
    public const string TreasuryShift = "treasury.shift";
    public const string TreasuryViewAllShifts = "treasury.view_all_shifts";
    public const string ReportsView = "reports.view";
    public const string ReportsProfit = "reports.profit";
    public const string UsersManage = "users.manage";
    public const string SettingsManage = "settings.manage";

    public static readonly IReadOnlyList<PermissionDefinition> Definitions =
    [
        new(CatalogView, "عرض الأصناف", "الأصناف"),
        new(CatalogManage, "إدارة الأصناف", "الأصناف"),
        new(PurchasingView, "عرض المشتريات", "المشتريات"),
        new(PurchasingPost, "ترحيل فواتير الشراء", "المشتريات"),
        new(PurchasingReturn, "مرتجعات الشراء", "المشتريات"),
        new(InventoryView, "عرض المخزون", "المخزون"),
        new(InventoryAdjust, "تسوية المخزون", "المخزون"),
        new(InventoryCount, "جرد المخزون", "المخزون"),
        new(SalesSell, "البيع (نقطة البيع)", "المبيعات"),
        new(SalesDiscount, "إعطاء خصم", "المبيعات"),
        new(SalesPriceOverride, "تغيير سعر البيع", "المبيعات"),
        new(SalesReturn, "مرتجع بيع بفاتورة", "المبيعات"),
        new(SalesReturnNoInvoice, "مرتجع بيع بدون فاتورة", "المبيعات"),
        new(CustomersManage, "إدارة العملاء", "العملاء"),
        new(CustomersCredit, "البيع الآجل", "العملاء"),
        new(TreasuryShift, "فتح وإغلاق الوردية", "الخزنة"),
        new(TreasuryViewAllShifts, "عرض كل الورديات", "الخزنة"),
        new(ReportsView, "عرض التقارير", "التقارير"),
        new(ReportsProfit, "عرض تقارير الأرباح", "التقارير"),
        new(UsersManage, "إدارة المستخدمين والأدوار", "الإدارة"),
        new(SettingsManage, "إدارة الفروع والإعدادات", "الإدارة"),
    ];

    public static readonly IReadOnlySet<string> AllCodes =
        Definitions.Select(d => d.Code).ToHashSet(StringComparer.Ordinal);

    public static bool IsValid(string code) => !string.IsNullOrWhiteSpace(code) && AllCodes.Contains(code);
}
