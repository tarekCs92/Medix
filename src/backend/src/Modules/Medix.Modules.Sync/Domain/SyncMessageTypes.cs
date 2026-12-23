namespace Medix.Modules.Sync.Domain;

public static class SyncClass
{
    public const string Platform = "platform";
    public const string Shared = "shared";
    public const string Branch = "branch";
    public const string Ledger = "ledger";
}

public static class SyncMessageTypes
{
    // Platform stream (Cloud -> Edge)
    public const string PlatformTenantUpserted = "platform.tenant.upserted";
    public const string PlatformPlanUpserted = "platform.plan.upserted";
    public const string PlatformMasterDrugUpserted = "platform.master_drug.upserted";

    // Shared stream (bidirectional, LWW)
    public const string IdentityBranchUpserted = "identity.branch.upserted";
    public const string IdentityRoleUpserted = "identity.role.upserted";
    public const string IdentityUserUpserted = "identity.user.upserted";
    public const string CatalogCategoryUpserted = "catalog.category.upserted";
    public const string CatalogProductUpserted = "catalog.product.upserted";
    public const string PurchasingSupplierUpserted = "purchasing.supplier.upserted";
    public const string CustomersCustomerUpserted = "customers.customer.upserted";

    // Branch stream (Edge -> Cloud)
    public const string InventoryBatchUpserted = "inventory.batch.upserted";
    public const string InventoryStockCountUpserted = "inventory.stock_count.upserted";
    public const string InventoryStockAdjustmentUpserted = "inventory.stock_adjustment.upserted";
    public const string InventoryProductLocationUpserted = "inventory.product_location.upserted";
    public const string InventoryPriceChangeUpserted = "inventory.price_change.upserted";
    public const string PurchasingOrderUpserted = "purchasing.purchase_order.upserted";
    public const string PurchasingInvoiceUpserted = "purchasing.purchase_invoice.upserted";
    public const string PurchasingReturnUpserted = "purchasing.purchase_return.upserted";
    public const string PurchasingSupplierPaymentUpserted = "purchasing.supplier_payment.upserted";
    public const string TreasuryShiftUpserted = "treasury.shift.upserted";
    public const string CustomersPaymentUpserted = "customers.customer_payment.upserted";
    public const string SalesInvoicePosted = "sales.invoice.posted";
    public const string SalesReturnPosted = "sales.return.posted";
    public const string SalesDeliveryOrderUpserted = "sales.delivery_order.upserted";
    public const string CustomersRefillUpserted = "customers.customer_refill.upserted";

    // Ledger stream (Edge -> Cloud, insert-only)
    public const string InventoryStockMovementInserted = "inventory.stock_movement.inserted";
    public const string PurchasingSupplierLedgerInserted = "purchasing.supplier_ledger.inserted";
    public const string TreasuryCashMovementInserted = "treasury.cash_movement.inserted";
    public const string CustomersCustomerLedgerInserted = "customers.customer_ledger.inserted";
    public const string CustomersLoyaltyLedgerInserted = "customers.loyalty_ledger.inserted";
    public const string IdentityActivityInserted = "identity.activity_log.inserted";

    public static string GetSyncClass(string type) => type switch
    {
        PlatformTenantUpserted or PlatformPlanUpserted or PlatformMasterDrugUpserted => SyncClass.Platform,

        IdentityBranchUpserted or IdentityRoleUpserted or IdentityUserUpserted
            or CatalogCategoryUpserted or CatalogProductUpserted
            or PurchasingSupplierUpserted or CustomersCustomerUpserted => SyncClass.Shared,

        InventoryStockMovementInserted or PurchasingSupplierLedgerInserted
            or TreasuryCashMovementInserted or CustomersCustomerLedgerInserted
            or CustomersLoyaltyLedgerInserted or IdentityActivityInserted => SyncClass.Ledger,

        _ => SyncClass.Branch,
    };

    public static string GetEntityLabel(string type) => type switch
    {
        PlatformTenantUpserted => "platform.tenants",
        PlatformPlanUpserted => "platform.plans",
        PlatformMasterDrugUpserted => "platform.master_drugs",
        IdentityBranchUpserted => "identity.branches",
        IdentityRoleUpserted => "identity.roles",
        IdentityUserUpserted => "identity.users",
        CatalogCategoryUpserted => "catalog.categories",
        CatalogProductUpserted => "catalog.products",
        PurchasingSupplierUpserted => "purchasing.suppliers",
        CustomersCustomerUpserted => "customers.customers",
        InventoryBatchUpserted => "inventory.batches",
        InventoryStockCountUpserted => "inventory.stock_counts",
        InventoryStockAdjustmentUpserted => "inventory.adjustments",
        InventoryProductLocationUpserted => "inventory.product_locations",
        InventoryPriceChangeUpserted => "inventory.price_changes",
        PurchasingOrderUpserted => "purchasing.purchase_orders",
        PurchasingInvoiceUpserted => "purchasing.purchase_invoices",
        PurchasingReturnUpserted => "purchasing.purchase_returns",
        PurchasingSupplierPaymentUpserted => "purchasing.supplier_payments",
        TreasuryShiftUpserted => "treasury.shifts",
        CustomersPaymentUpserted => "customers.customer_payments",
        SalesInvoicePosted => "sales.sales_invoices",
        SalesReturnPosted => "sales.sales_returns",
        SalesDeliveryOrderUpserted => "sales.delivery_orders",
        CustomersRefillUpserted => "customers.customer_refills",
        CustomersLoyaltyLedgerInserted => "customers.loyalty_ledger",
        IdentityActivityInserted => "identity.activity_log",
        InventoryStockMovementInserted => "inventory.stock_movements",
        PurchasingSupplierLedgerInserted => "purchasing.supplier_ledger",
        TreasuryCashMovementInserted => "treasury.cash_movements",
        CustomersCustomerLedgerInserted => "customers.customer_ledger",
        _ => type,
    };
}
