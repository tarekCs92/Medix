using System.Text.Json;
using Medix.Modules.Catalog.Domain;
using Medix.Modules.Customers.Domain;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Inventory.Domain;
using Medix.Modules.Platform.Domain;
using Medix.Modules.Purchasing.Domain;
using Medix.Modules.Sales.Domain;
using Medix.Modules.Sync.Domain;
using Medix.Modules.Treasury.Domain;

namespace Medix.Modules.Sync.Infrastructure;

internal static class SyncJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T Deserialize<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, Options)
        ?? throw new InvalidOperationException($"Failed to deserialize sync payload as {typeof(T).Name}.");
}

internal static class SyncPayloadMapper
{
    // --- Platform ---

    public static TenantPayload ToPayload(Tenant t) => new(
        t.Id, t.Slug, t.NameAr, t.NameEn, t.LegalName, t.TaxRegNo, t.CommercialRegNo,
        t.Phone, t.Email, t.LogoUrl, t.Status, t.CreatedAt, t.CreatedBy, t.UpdatedAt, t.UpdatedBy, t.OriginNodeId);

    public static PlanPayload ToPayload(Plan p) => new(
        p.Id, p.Code, p.NameAr, p.NameEn, p.MaxBranches, p.Features, p.MonthlyPricePerBranch,
        p.IsActive, p.CreatedAt, p.CreatedBy, p.UpdatedAt, p.UpdatedBy, p.OriginNodeId);

    public static MasterDrugPayload ToPayload(MasterDrug m, IEnumerable<MasterDrugBarcode> barcodes) => new(
        m.Id, m.Code, m.TradeNameEn, m.TradeNameAr, m.GenericName, m.TherapeuticClass, m.Strength,
        m.DosageForm, m.Manufacturer, m.PackDescription, m.UnitsTemplate, m.OfficialPrice, m.ProductType,
        m.RequiresPrescription, m.EdaRegNo, m.IsActive, m.SearchText, m.CreatedAt, m.CreatedBy, m.UpdatedAt,
        m.UpdatedBy, m.OriginNodeId,
        barcodes.OrderBy(b => b.Barcode).Select(b => new MasterDrugBarcodePayload(b.Id, b.Barcode, b.UnitFactor)).ToList());

    // --- Identity ---

    public static BranchPayload ToPayload(Branch b) => new(
        b.Id, b.TenantId, b.Code, b.Name, b.Address, b.City, b.Area, b.Phone, b.Lat, b.Lng,
        b.OperationMode, b.IsMain, b.IsActive, b.Settings, b.CreatedAt, b.CreatedBy, b.UpdatedAt, b.UpdatedBy, b.IsDeleted, b.OriginNodeId);

    public static RolePayload ToPayload(Role r, IEnumerable<RolePermission> perms) => new(
        r.Id, r.TenantId, r.Name, r.Description, r.IsSystem, r.CreatedAt, r.CreatedBy, r.UpdatedAt, r.UpdatedBy, r.IsDeleted, r.OriginNodeId,
        perms.Select(p => p.Permission).OrderBy(p => p, StringComparer.Ordinal).ToList());

    public static UserPayload ToPayload(User u, IEnumerable<Guid> roleIds, IEnumerable<Guid> branchIds) => new(
        u.Id, u.TenantId, u.UserName, u.FullName, u.Phone, u.PasswordHash, u.SecurityStamp,
        u.IsOwner, u.IsActive, u.DefaultBranchId, u.CreatedAt, u.CreatedBy, u.UpdatedAt, u.UpdatedBy, u.IsDeleted, u.OriginNodeId,
        roleIds.Distinct().OrderBy(x => x).ToList(),
        branchIds.Distinct().OrderBy(x => x).ToList(),
        u.PinHash);

    public static ActivityPayload ToPayload(ActivityEntry e) => new(
        e.Id, e.TenantId, e.BranchId, e.Action, e.OccurredAt, e.UserId, e.ApprovedBy, e.Amount,
        e.DocType, e.DocId, e.DocNumber, e.Details, e.CreatedAt, e.CreatedBy, e.OriginNodeId);

    // --- Catalog ---

    public static CategoryPayload ToPayload(Category c) => new(
        c.Id, c.TenantId, c.NameAr, c.NameEn, c.ParentId, c.Sort,
        c.CreatedAt, c.CreatedBy, c.UpdatedAt, c.UpdatedBy, c.IsDeleted, c.OriginNodeId);

    public static ProductPayload ToPayload(Product p, IEnumerable<ProductUnit> units, IEnumerable<ProductBarcode> barcodes) => new(
        p.Id, p.TenantId, p.MasterDrugId, p.Code, p.NameAr, p.NameEn, p.GenericName, p.TherapeuticClass,
        p.Manufacturer, p.CategoryId, p.ProductType, p.RequiresPrescription, p.TrackExpiry, p.TaxRate,
        p.PriceUnitId, p.DefaultSaleUnitId, p.ReorderLevelBase, p.IsActive, p.SearchText,
        p.CreatedAt, p.CreatedBy, p.UpdatedAt, p.UpdatedBy, p.IsDeleted, p.OriginNodeId,
        units.OrderBy(u => u.Sort).ThenBy(u => u.Id).Select(u => new ProductUnitPayload(
            u.Id, u.TenantId, u.ProductId, u.Name, u.Factor, u.IsBase, u.IsSellable, u.IsPurchasable, u.Sort,
            u.CreatedAt, u.CreatedBy, u.UpdatedAt, u.UpdatedBy, u.IsDeleted, u.OriginNodeId)).ToList(),
        barcodes.OrderBy(b => b.Barcode).ThenBy(b => b.Id).Select(b => new ProductBarcodePayload(
            b.Id, b.TenantId, b.ProductId, b.UnitId, b.Barcode,
            b.CreatedAt, b.CreatedBy, b.UpdatedAt, b.UpdatedBy, b.IsDeleted, b.OriginNodeId)).ToList(),
        p.IsReturnable);

    // --- Purchasing ---

    public static SupplierPayload ToPayload(Supplier s) => new(
        s.Id, s.TenantId, s.Name, s.Phone, s.Address, s.ContactPerson, s.TaxRegNo, s.PaymentTermsDays,
        s.Notes, s.IsActive, s.CreatedAt, s.CreatedBy, s.UpdatedAt, s.UpdatedBy, s.IsDeleted, s.OriginNodeId);

    public static PurchaseInvoicePayload ToPayload(PurchaseInvoice i, IEnumerable<PurchaseInvoiceLine> lines) => new(
        i.Id, i.TenantId, i.BranchId, i.Number, i.SupplierId, i.SupplierInvoiceNo, i.InvoiceDate, i.DueDate,
        i.Status, i.PaymentType, i.Subtotal, i.LinesDiscount, i.InvoiceDiscount, i.TaxTotal, i.Total, i.PaidAmount,
        i.PostedAt, i.PostedBy, i.Notes, i.CreatedAt, i.CreatedBy, i.UpdatedAt, i.UpdatedBy, i.IsDeleted, i.OriginNodeId,
        lines.OrderBy(l => l.LineNo).Select(l => new PurchaseInvoiceLinePayload(
            l.Id, l.TenantId, l.BranchId, l.LineNo, l.PurchaseInvoiceId, l.ProductId, l.UnitId, l.UnitFactor,
            l.Qty, l.BonusQty, l.UnitCost, l.DiscountPct, l.DiscountAmount, l.TaxRate, l.LineTotal,
            l.BatchNo, l.ExpiryDate, l.SellPrice, l.BatchId)).ToList(),
        i.PurchaseOrderId);

    public static PurchaseOrderPayload ToPayload(PurchaseOrder o, IEnumerable<PurchaseOrderLine> lines) => new(
        o.Id, o.TenantId, o.BranchId, o.Number, o.SupplierId, o.OrderDate, o.ExpectedDate, o.Status, o.EstimatedTotal, o.Notes,
        o.CreatedAt, o.CreatedBy, o.UpdatedAt, o.UpdatedBy, o.IsDeleted, o.OriginNodeId,
        lines.OrderBy(l => l.LineNo).Select(l => new PurchaseOrderLinePayload(
            l.Id, l.TenantId, l.BranchId, l.LineNo, l.PurchaseOrderId, l.ProductId, l.UnitId, l.UnitFactor,
            l.Qty, l.QtyBase, l.ReceivedQtyBase, l.UnitCost)).ToList());

    public static PurchaseReturnPayload ToPayload(PurchaseReturn r, IEnumerable<PurchaseReturnLine> lines) => new(
        r.Id, r.TenantId, r.BranchId, r.Number, r.SupplierId, r.OriginalInvoiceId, r.ReturnDate,
        r.Status, r.Total, r.Settlement, r.PostedAt, r.PostedBy, r.Notes,
        r.CreatedAt, r.CreatedBy, r.UpdatedAt, r.UpdatedBy, r.IsDeleted, r.OriginNodeId,
        lines.OrderBy(l => l.LineNo).Select(l => new PurchaseReturnLinePayload(
            l.Id, l.TenantId, l.BranchId, l.LineNo, l.PurchaseReturnId, l.ProductId, l.BatchId,
            l.UnitId, l.UnitFactor, l.Qty, l.UnitCost, l.LineTotal, l.Reason)).ToList());

    public static SupplierPaymentPayload ToPayload(SupplierPayment p) => new(
        p.Id, p.TenantId, p.BranchId, p.Number, p.SupplierId, p.Amount, p.Method, p.Reference,
        p.PaidAt, p.ShiftId, p.Notes, p.CreatedAt, p.CreatedBy, p.UpdatedAt, p.UpdatedBy, p.IsDeleted, p.OriginNodeId);

    public static SupplierLedgerPayload ToPayload(SupplierLedgerEntry e) => new(
        e.Id, e.TenantId, e.BranchId, e.SupplierId, e.EntryType, e.Amount, e.DocType, e.DocId,
        e.OccurredAt, e.Note, e.CreatedAt, e.CreatedBy, e.OriginNodeId);

    // --- Inventory ---

    public static BatchPayload ToPayload(Batch b) => new(
        b.Id, b.TenantId, b.BranchId, b.ProductId, b.BatchNo, b.ExpiryDate, b.SellPrice, b.PriceUnitFactor,
        b.UnitCostBase, b.Source, b.FirstReceivedAt, b.IsBlocked,
        b.CreatedAt, b.CreatedBy, b.UpdatedAt, b.UpdatedBy, b.IsDeleted, b.OriginNodeId);

    public static StockCountPayload ToPayload(StockCount c, IEnumerable<StockCountLine> lines) => new(
        c.Id, c.TenantId, c.BranchId, c.Number, c.Scope, c.CategoryId, c.Status, c.StartedAt,
        c.PostedAt, c.PostedBy, c.Notes, c.CreatedAt, c.CreatedBy, c.UpdatedAt, c.UpdatedBy, c.IsDeleted, c.OriginNodeId,
        lines.OrderBy(l => l.LineNo).Select(l => new StockCountLinePayload(
            l.Id, l.TenantId, l.BranchId, l.LineNo, l.CountId, l.ProductId, l.BatchId,
            l.SystemQtyBase, l.CountedQtyBase, l.DiffQtyBase)).ToList(),
        c.Shelf);

    public static ProductLocationPayload ToPayload(ProductLocation l) => new(
        l.Id, l.TenantId, l.BranchId, l.ProductId, l.Shelf,
        l.CreatedAt, l.CreatedBy, l.UpdatedAt, l.UpdatedBy, l.IsDeleted, l.OriginNodeId);

    public static PriceChangePayload ToPayload(PriceChange c, IEnumerable<PriceChangeLine> lines) => new(
        c.Id, c.TenantId, c.BranchId, c.Number, c.ChangedAt, c.Reason,
        c.CreatedAt, c.CreatedBy, c.UpdatedAt, c.UpdatedBy, c.IsDeleted, c.OriginNodeId,
        lines.OrderBy(l => l.LineNo).Select(l => new PriceChangeLinePayload(
            l.Id, l.TenantId, l.BranchId, l.LineNo, l.PriceChangeId, l.ProductId, l.BatchId,
            l.OldPrice, l.NewPrice, l.PriceUnitFactor, l.QtyBase)).ToList());

    public static StockAdjustmentPayload ToPayload(StockAdjustment a, IEnumerable<StockAdjustmentLine> lines) => new(
        a.Id, a.TenantId, a.BranchId, a.Number, a.Reason, a.Status, a.PostedAt, a.PostedBy, a.Notes,
        a.CreatedAt, a.CreatedBy, a.UpdatedAt, a.UpdatedBy, a.IsDeleted, a.OriginNodeId,
        lines.OrderBy(l => l.LineNo).Select(l => new StockAdjustmentLinePayload(
            l.Id, l.TenantId, l.BranchId, l.LineNo, l.AdjustmentId, l.ProductId, l.BatchId, l.QtyBase, l.UnitCostBase)).ToList());

    public static StockMovementPayload ToPayload(StockMovement m) => new(
        m.Id, m.TenantId, m.BranchId, m.ProductId, m.BatchId, m.QtyBase, m.MovementType, m.DocType,
        m.DocId, m.DocLineId, m.UnitCostBase, m.OccurredAt, m.Note, m.CreatedAt, m.CreatedBy, m.OriginNodeId);

    // --- Treasury ---

    public static ShiftPayload ToPayload(Shift s) => new(
        s.Id, s.TenantId, s.BranchId, s.Number, s.UserId, s.TerminalName, s.OpenedAt, s.OpeningCash,
        s.ClosedAt, s.ClosedBy, s.ExpectedCash, s.CountedCash, s.Difference, s.Status, s.Notes,
        s.CreatedAt, s.CreatedBy, s.UpdatedAt, s.UpdatedBy, s.IsDeleted, s.OriginNodeId);

    public static CashMovementPayload ToPayload(CashMovement m) => new(
        m.Id, m.TenantId, m.BranchId, m.ShiftId, m.Type, m.Method, m.Amount, m.DocType, m.DocId,
        m.OccurredAt, m.Note, m.CreatedAt, m.CreatedBy, m.OriginNodeId);

    // --- Customers ---

    public static CustomerPayload ToPayload(Customer c) => new(
        c.Id, c.TenantId, c.Code, c.Name, c.Phone, c.Phone2, c.Address, c.AllowCredit, c.CreditLimit,
        c.Notes, c.IsActive, c.CreatedAt, c.CreatedBy, c.UpdatedAt, c.UpdatedBy, c.IsDeleted, c.OriginNodeId);

    public static CustomerPaymentPayload ToPayload(CustomerPayment p) => new(
        p.Id, p.TenantId, p.BranchId, p.Number, p.CustomerId, p.Amount, p.Method, p.ReceivedAt,
        p.ShiftId, p.Notes, p.CreatedAt, p.CreatedBy, p.UpdatedAt, p.UpdatedBy, p.IsDeleted, p.OriginNodeId);

    public static CustomerLedgerPayload ToPayload(CustomerLedgerEntry e) => new(
        e.Id, e.TenantId, e.BranchId, e.CustomerId, e.EntryType, e.Amount, e.DocType, e.DocId,
        e.OccurredAt, e.Note, e.CreatedAt, e.CreatedBy, e.OriginNodeId);

    public static LoyaltyLedgerPayload ToPayload(LoyaltyEntry e) => new(
        e.Id, e.TenantId, e.BranchId, e.CustomerId, e.EntryType, e.Points, e.Amount, e.DocType, e.DocId,
        e.OccurredAt, e.Note, e.CreatedAt, e.CreatedBy, e.OriginNodeId);

    public static CustomerRefillPayload ToPayload(CustomerRefill r) => new(
        r.Id, r.TenantId, r.BranchId, r.CustomerId, r.ProductId, r.UnitId, r.UnitFactor, r.Qty, r.QtyBase,
        r.IntervalDays, r.NextDueOn, r.LastDispensedAt, r.LastRemindedAt, r.Note,
        r.CreatedAt, r.CreatedBy, r.UpdatedAt, r.UpdatedBy, r.IsDeleted, r.OriginNodeId);

    // --- Sales ---

    public static DeliveryOrderPayload ToPayload(DeliveryOrder d) => new(
        d.Id, d.TenantId, d.BranchId, d.InvoiceId, d.CustomerId, d.ContactName, d.Phone, d.Address, d.CourierName,
        d.DeliveryFee, d.Status, d.Notes, d.DispatchedAt, d.ClosedAt, d.CollectedMethod, d.CollectedAmount,
        d.CollectedShiftId, d.CreatedAt, d.CreatedBy, d.UpdatedAt, d.UpdatedBy, d.IsDeleted, d.OriginNodeId);

    public static SalesInvoicePayload ToPayload(
        SalesInvoice i,
        IEnumerable<SalesInvoiceLine> lines,
        IEnumerable<SalePayment> payments) => new(
        i.Id, i.TenantId, i.BranchId, i.Number, i.ShiftId, i.CashierId, i.CustomerId, i.Source, i.IssuedAt,
        i.Subtotal, i.DiscountTotal, i.TaxTotal, i.Rounding, i.Total, i.PaidTotal, i.ChangeDue, i.Notes,
        i.PrintedCount, i.EReceiptUuid, i.CreatedAt, i.CreatedBy, i.UpdatedAt, i.UpdatedBy, i.IsDeleted, i.OriginNodeId,
        lines.OrderBy(l => l.LineNo).Select(l => new SalesInvoiceLinePayload(
            l.Id, l.TenantId, l.BranchId, l.LineNo, l.InvoiceId, l.ProductId, l.BatchId, l.UnitId, l.UnitFactor,
            l.Qty, l.QtyBase, l.UnitPrice, l.DiscountAmount, l.TaxRate, l.TaxAmount, l.LineTotal, l.UnitCostBase)).ToList(),
        ToPayloads(payments),
        i.LoyaltyPointsEarned, i.LoyaltyPointsRedeemed, i.LoyaltyDiscount);

    private static List<SalePaymentPayload> ToPayloads(IEnumerable<SalePayment> payments) =>
        payments.OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).Select(p => new SalePaymentPayload(
            p.Id, p.TenantId, p.BranchId, p.InvoiceId, p.ReturnId, p.Method, p.Amount, p.Reference, p.ShiftId,
            p.CreatedAt, p.CreatedBy, p.OriginNodeId)).ToList();

    public static SalesReturnPayload ToPayload(
        SalesReturn r,
        IEnumerable<SalesReturnLine> lines,
        IEnumerable<SalePayment> refunds) => new(
        r.Id, r.TenantId, r.BranchId, r.Number, r.OriginalInvoiceId, r.ShiftId, r.CashierId, r.CustomerId,
        r.IssuedAt, r.Total, r.RefundMethod, r.Reason,
        r.CreatedAt, r.CreatedBy, r.UpdatedAt, r.UpdatedBy, r.IsDeleted, r.OriginNodeId,
        lines.OrderBy(l => l.LineNo).Select(l => new SalesReturnLinePayload(
            l.Id, l.TenantId, l.BranchId, l.LineNo, l.ReturnId, l.OriginalLineId, l.ProductId, l.BatchId,
            l.UnitId, l.UnitFactor, l.Qty, l.QtyBase, l.UnitPrice, l.LineTotal, l.UnitCostBase, l.Restock)).ToList(),
        ToPayloads(refunds));
}
