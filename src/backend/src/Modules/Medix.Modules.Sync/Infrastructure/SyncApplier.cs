using System.Data;
using Medix.Infrastructure.Persistence;
using Medix.Infrastructure.Tenancy;
using Medix.Modules.Catalog.Domain;
using Medix.Modules.Catalog.Infrastructure;
using Medix.Modules.Customers.Domain;
using Medix.Modules.Customers.Infrastructure;
using Medix.Modules.Identity.Domain;
using Medix.Modules.Identity.Infrastructure;
using Medix.Modules.Inventory.Domain;
using Medix.Modules.Inventory.Infrastructure;
using Medix.Modules.Platform.Domain;
using Medix.Modules.Platform.Infrastructure;
using Medix.Modules.Purchasing.Domain;
using Medix.Modules.Purchasing.Infrastructure;
using Medix.Modules.Sales.Domain;
using Medix.Modules.Sales.Infrastructure;
using Medix.Modules.Sync.Domain;
using Medix.Modules.Treasury.Domain;
using Medix.Modules.Treasury.Infrastructure;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Medix.Modules.Sync.Infrastructure;

public sealed record SyncApplyResult(bool Applied, bool SkippedByLww, bool ConflictLogged);

/// <summary>
/// Unified applier for synced aggregate snapshots (Cloud Push, Edge Pull, Edge Bootstrap).
/// Always runs inside <see cref="SyncApplyScope"/> so audit/outbox interceptors stay silent.
/// </summary>
public sealed class SyncApplier(
    PlatformDbContext platformDb,
    IdentityDbContext identityDb,
    CatalogDbContext catalogDb,
    InventoryDbContext inventoryDb,
    PurchasingDbContext purchasingDb,
    TreasuryDbContext treasuryDb,
    CustomersDbContext customersDb,
    SalesDbContext salesDb,
    SyncDbContext syncDb,
    ISharedSqlSession sqlSession,
    TimeProvider clock)
{
    public async Task<SyncApplyResult> ApplyAsync(
        string type,
        string payloadJson,
        bool isBootstrap,
        bool updateStockBalanceOnMovement,
        CancellationToken ct)
    {
        using var applyScope = SyncApplyScope.Begin();
        return type switch
        {
            SyncMessageTypes.PlatformTenantUpserted => await ApplyTenantAsync(SyncJson.Deserialize<TenantPayload>(payloadJson), ct),
            SyncMessageTypes.PlatformPlanUpserted => await ApplyPlanAsync(SyncJson.Deserialize<PlanPayload>(payloadJson), ct),
            SyncMessageTypes.PlatformMasterDrugUpserted => await ApplyMasterDrugAsync(SyncJson.Deserialize<MasterDrugPayload>(payloadJson), ct),

            SyncMessageTypes.IdentityBranchUpserted => await ApplyBranchAsync(SyncJson.Deserialize<BranchPayload>(payloadJson), isBootstrap, ct),
            SyncMessageTypes.IdentityRoleUpserted => await ApplyRoleAsync(SyncJson.Deserialize<RolePayload>(payloadJson), isBootstrap, ct),
            SyncMessageTypes.IdentityUserUpserted => await ApplyUserAsync(SyncJson.Deserialize<UserPayload>(payloadJson), isBootstrap, ct),

            SyncMessageTypes.CatalogCategoryUpserted => await ApplyCategoryAsync(SyncJson.Deserialize<CategoryPayload>(payloadJson), isBootstrap, ct),
            SyncMessageTypes.CatalogProductUpserted => await ApplyProductAsync(SyncJson.Deserialize<ProductPayload>(payloadJson), isBootstrap, ct),

            SyncMessageTypes.PurchasingSupplierUpserted => await ApplySupplierAsync(SyncJson.Deserialize<SupplierPayload>(payloadJson), isBootstrap, ct),
            SyncMessageTypes.PurchasingOrderUpserted => await ApplyPurchaseOrderAsync(SyncJson.Deserialize<PurchaseOrderPayload>(payloadJson), ct),
            SyncMessageTypes.InventoryProductLocationUpserted => await ApplyProductLocationAsync(SyncJson.Deserialize<ProductLocationPayload>(payloadJson), ct),
            SyncMessageTypes.InventoryPriceChangeUpserted => await ApplyPriceChangeAsync(SyncJson.Deserialize<PriceChangePayload>(payloadJson), ct),
            SyncMessageTypes.PurchasingInvoiceUpserted => await ApplyPurchaseInvoiceAsync(SyncJson.Deserialize<PurchaseInvoicePayload>(payloadJson), ct),
            SyncMessageTypes.PurchasingReturnUpserted => await ApplyPurchaseReturnAsync(SyncJson.Deserialize<PurchaseReturnPayload>(payloadJson), ct),
            SyncMessageTypes.PurchasingSupplierPaymentUpserted => await ApplySupplierPaymentAsync(SyncJson.Deserialize<SupplierPaymentPayload>(payloadJson), ct),
            SyncMessageTypes.PurchasingSupplierLedgerInserted => await ApplySupplierLedgerAsync(SyncJson.Deserialize<SupplierLedgerPayload>(payloadJson), ct),

            SyncMessageTypes.InventoryBatchUpserted => await ApplyBatchAsync(SyncJson.Deserialize<BatchPayload>(payloadJson), ct),
            SyncMessageTypes.InventoryStockCountUpserted => await ApplyStockCountAsync(SyncJson.Deserialize<StockCountPayload>(payloadJson), ct),
            SyncMessageTypes.InventoryStockAdjustmentUpserted => await ApplyStockAdjustmentAsync(SyncJson.Deserialize<StockAdjustmentPayload>(payloadJson), ct),
            SyncMessageTypes.InventoryStockMovementInserted => await ApplyStockMovementAsync(SyncJson.Deserialize<StockMovementPayload>(payloadJson), updateStockBalanceOnMovement, ct),

            SyncMessageTypes.TreasuryShiftUpserted => await ApplyShiftAsync(SyncJson.Deserialize<ShiftPayload>(payloadJson), ct),
            SyncMessageTypes.TreasuryCashMovementInserted => await ApplyCashMovementAsync(SyncJson.Deserialize<CashMovementPayload>(payloadJson), ct),

            SyncMessageTypes.CustomersCustomerUpserted => await ApplyCustomerAsync(SyncJson.Deserialize<CustomerPayload>(payloadJson), isBootstrap, ct),
            SyncMessageTypes.CustomersPaymentUpserted => await ApplyCustomerPaymentAsync(SyncJson.Deserialize<CustomerPaymentPayload>(payloadJson), ct),
            SyncMessageTypes.CustomersCustomerLedgerInserted => await ApplyCustomerLedgerAsync(SyncJson.Deserialize<CustomerLedgerPayload>(payloadJson), ct),

            SyncMessageTypes.SalesInvoicePosted => await ApplySalesInvoiceAsync(SyncJson.Deserialize<SalesInvoicePayload>(payloadJson), ct),
            SyncMessageTypes.CustomersLoyaltyLedgerInserted => await ApplyLoyaltyAsync(SyncJson.Deserialize<LoyaltyLedgerPayload>(payloadJson), ct),
            SyncMessageTypes.CustomersRefillUpserted => await ApplyRefillAsync(SyncJson.Deserialize<CustomerRefillPayload>(payloadJson), ct),
            SyncMessageTypes.IdentityActivityInserted => await ApplyActivityAsync(SyncJson.Deserialize<ActivityPayload>(payloadJson), ct),
            SyncMessageTypes.SalesDeliveryOrderUpserted => await ApplyDeliveryOrderAsync(SyncJson.Deserialize<DeliveryOrderPayload>(payloadJson), ct),
            SyncMessageTypes.SalesReturnPosted => await ApplySalesReturnAsync(SyncJson.Deserialize<SalesReturnPayload>(payloadJson), ct),

            _ => throw new InvalidOperationException($"Unsupported sync message type '{type}'."),
        };
    }

    // --- Platform ---

    private async Task<SyncApplyResult> ApplyTenantAsync(TenantPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(platformDb, ct);
        var existing = await platformDb.Tenants.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == p.Id, ct);
        if (existing is null)
        {
            existing = new Tenant { Id = p.Id, Slug = p.Slug, NameAr = p.NameAr };
            platformDb.Tenants.Add(existing);
        }

        existing.Slug = p.Slug;
        existing.NameAr = p.NameAr;
        existing.NameEn = p.NameEn;
        existing.LegalName = p.LegalName;
        existing.TaxRegNo = p.TaxRegNo;
        existing.CommercialRegNo = p.CommercialRegNo;
        existing.Phone = p.Phone;
        existing.Email = p.Email;
        existing.LogoUrl = p.LogoUrl;
        existing.Status = p.Status;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.OriginNodeId = p.OriginNodeId;

        await platformDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    private async Task<SyncApplyResult> ApplyPlanAsync(PlanPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(platformDb, ct);
        var existing = await platformDb.Plans.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == p.Id, ct);
        if (existing is null)
        {
            existing = new Plan { Id = p.Id, Code = p.Code, NameAr = p.NameAr };
            platformDb.Plans.Add(existing);
        }

        existing.Code = p.Code;
        existing.NameAr = p.NameAr;
        existing.NameEn = p.NameEn;
        existing.MaxBranches = p.MaxBranches;
        existing.Features = p.Features;
        existing.MonthlyPricePerBranch = p.MonthlyPricePerBranch;
        existing.IsActive = p.IsActive;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.OriginNodeId = p.OriginNodeId;

        await platformDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    private async Task<SyncApplyResult> ApplyMasterDrugAsync(MasterDrugPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(platformDb, ct);
        var existing = await platformDb.MasterDrugs.IgnoreQueryFilters()
            .Include(m => m.Barcodes)
            .FirstOrDefaultAsync(x => x.Id == p.Id, ct);

        if (existing is null)
        {
            existing = new MasterDrug
            {
                Id = p.Id,
                Code = p.Code,
                TradeNameEn = p.TradeNameEn,
                TradeNameAr = p.TradeNameAr,
                GenericName = p.GenericName,
            };
            platformDb.MasterDrugs.Add(existing);
        }

        existing.Code = p.Code;
        existing.TradeNameEn = p.TradeNameEn;
        existing.TradeNameAr = p.TradeNameAr;
        existing.GenericName = p.GenericName;
        existing.TherapeuticClass = p.TherapeuticClass;
        existing.Strength = p.Strength;
        existing.DosageForm = p.DosageForm;
        existing.Manufacturer = p.Manufacturer;
        existing.PackDescription = p.PackDescription;
        existing.UnitsTemplate = p.UnitsTemplate;
        existing.OfficialPrice = p.OfficialPrice;
        existing.ProductType = p.ProductType;
        existing.RequiresPrescription = p.RequiresPrescription;
        existing.EdaRegNo = p.EdaRegNo;
        existing.IsActive = p.IsActive;
        existing.SearchText = p.SearchText;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.OriginNodeId = p.OriginNodeId;

        if (existing.Barcodes.Count > 0)
        {
            platformDb.MasterDrugBarcodes.RemoveRange(existing.Barcodes);
        }

        foreach (var b in p.Barcodes)
        {
            platformDb.MasterDrugBarcodes.Add(new MasterDrugBarcode
            {
                Id = b.Id,
                MasterDrugId = p.Id,
                Barcode = b.Barcode,
                UnitFactor = b.UnitFactor,
            });
        }

        await platformDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    // --- Identity (shared) ---

    private async Task<SyncApplyResult> ApplyBranchAsync(BranchPayload p, bool isBootstrap, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(identityDb, ct);
        var existing = await identityDb.Branches.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == p.Id, ct);
        bool conflict = false;

        if (existing is not null && !isBootstrap)
        {
            var outcome = SyncConflictResolver.ResolveLww(p.UpdatedAt, p.OriginNodeId, existing.UpdatedAt, existing.OriginNodeId);
            if (outcome == LwwOutcome.ExistingWins)
            {
                if (existing.OriginNodeId != p.OriginNodeId)
                {
                    await LogConflictAsync(p.TenantId, "identity.branches", p.Id,
                        SyncJson.Serialize(SyncPayloadMapper.ToPayload(existing)), SyncJson.Serialize(p),
                        existing.OriginNodeId, p.OriginNodeId, ct);
                    conflict = true;
                }

                return new(false, true, conflict);
            }

            if (existing.OriginNodeId != p.OriginNodeId)
            {
                await LogConflictAsync(p.TenantId, "identity.branches", p.Id,
                    SyncJson.Serialize(p), SyncJson.Serialize(SyncPayloadMapper.ToPayload(existing)),
                    p.OriginNodeId, existing.OriginNodeId, ct);
                conflict = true;
            }
        }

        if (existing is null)
        {
            existing = new Branch { Id = p.Id, TenantId = p.TenantId, Code = p.Code, Name = p.Name };
            identityDb.Branches.Add(existing);
        }

        existing.TenantId = p.TenantId;
        existing.Code = p.Code;
        existing.Name = p.Name;
        existing.Address = p.Address;
        existing.City = p.City;
        existing.Area = p.Area;
        existing.Phone = p.Phone;
        existing.Lat = p.Lat;
        existing.Lng = p.Lng;
        existing.OperationMode = p.OperationMode;
        existing.IsMain = p.IsMain;
        existing.IsActive = p.IsActive;
        existing.Settings = p.Settings;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        await identityDb.SaveChangesAsync(ct);
        return new(true, false, conflict);
    }

    private async Task<SyncApplyResult> ApplyRoleAsync(RolePayload p, bool isBootstrap, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(identityDb, ct);
        var existing = await identityDb.Roles.IgnoreQueryFilters()
            .Include(r => r.Permissions)
            .FirstOrDefaultAsync(x => x.Id == p.Id, ct);
        bool conflict = false;

        if (existing is not null && !isBootstrap)
        {
            var outcome = SyncConflictResolver.ResolveLww(p.UpdatedAt, p.OriginNodeId, existing.UpdatedAt, existing.OriginNodeId);
            if (outcome == LwwOutcome.ExistingWins)
            {
                if (existing.OriginNodeId != p.OriginNodeId && p.TenantId is { } tid1)
                {
                    await LogConflictAsync(tid1, "identity.roles", p.Id,
                        SyncJson.Serialize(SyncPayloadMapper.ToPayload(existing, existing.Permissions)), SyncJson.Serialize(p),
                        existing.OriginNodeId, p.OriginNodeId, ct);
                    conflict = true;
                }

                return new(false, true, conflict);
            }

            if (existing.OriginNodeId != p.OriginNodeId && p.TenantId is { } tid2)
            {
                await LogConflictAsync(tid2, "identity.roles", p.Id,
                    SyncJson.Serialize(p), SyncJson.Serialize(SyncPayloadMapper.ToPayload(existing, existing.Permissions)),
                    p.OriginNodeId, existing.OriginNodeId, ct);
                conflict = true;
            }
        }

        if (existing is null)
        {
            existing = new Role { Id = p.Id, TenantId = p.TenantId, Name = p.Name };
            identityDb.Roles.Add(existing);
        }

        existing.TenantId = p.TenantId;
        existing.Name = p.Name;
        existing.Description = p.Description;
        existing.IsSystem = p.IsSystem;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        if (existing.Permissions.Count > 0)
        {
            identityDb.RolePermissions.RemoveRange(existing.Permissions);
        }

        foreach (string perm in p.Permissions.Distinct(StringComparer.Ordinal))
        {
            identityDb.RolePermissions.Add(new RolePermission { RoleId = p.Id, Permission = perm });
        }

        await identityDb.SaveChangesAsync(ct);
        return new(true, false, conflict);
    }

    private async Task<SyncApplyResult> ApplyUserAsync(UserPayload p, bool isBootstrap, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(identityDb, ct);
        var existing = await identityDb.Users.IgnoreQueryFilters()
            .Include(u => u.UserRoles)
            .Include(u => u.UserBranches)
            .FirstOrDefaultAsync(x => x.Id == p.Id, ct);
        bool conflict = false;

        if (existing is not null && !isBootstrap)
        {
            var outcome = SyncConflictResolver.ResolveLww(p.UpdatedAt, p.OriginNodeId, existing.UpdatedAt, existing.OriginNodeId);
            if (outcome == LwwOutcome.ExistingWins)
            {
                if (existing.OriginNodeId != p.OriginNodeId)
                {
                    await LogConflictAsync(p.TenantId, "identity.users", p.Id,
                        SyncJson.Serialize(SyncPayloadMapper.ToPayload(existing, existing.UserRoles.Select(r => r.RoleId), existing.UserBranches.Select(b => b.BranchId))),
                        SyncJson.Serialize(p), existing.OriginNodeId, p.OriginNodeId, ct);
                    conflict = true;
                }

                return new(false, true, conflict);
            }

            if (existing.OriginNodeId != p.OriginNodeId)
            {
                await LogConflictAsync(p.TenantId, "identity.users", p.Id,
                    SyncJson.Serialize(p),
                    SyncJson.Serialize(SyncPayloadMapper.ToPayload(existing, existing.UserRoles.Select(r => r.RoleId), existing.UserBranches.Select(b => b.BranchId))),
                    p.OriginNodeId, existing.OriginNodeId, ct);
                conflict = true;
            }
        }

        if (existing is null)
        {
            existing = new User { Id = p.Id, TenantId = p.TenantId, UserName = p.UserName, FullName = p.FullName };
            identityDb.Users.Add(existing);
        }

        existing.TenantId = p.TenantId;
        existing.UserName = p.UserName;
        existing.FullName = p.FullName;
        existing.Phone = p.Phone;
        existing.PasswordHash = p.PasswordHash;
        existing.PinHash = p.PinHash;
        existing.SecurityStamp = p.SecurityStamp;
        existing.IsOwner = p.IsOwner;
        existing.IsActive = p.IsActive;
        existing.DefaultBranchId = p.DefaultBranchId;
        // Preserve local FailedLogins / LockoutEnd / PinFailures / PinLockoutEnd.
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        if (existing.UserRoles.Count > 0) identityDb.UserRoles.RemoveRange(existing.UserRoles);
        if (existing.UserBranches.Count > 0) identityDb.UserBranches.RemoveRange(existing.UserBranches);

        foreach (Guid roleId in p.RoleIds.Distinct())
        {
            identityDb.UserRoles.Add(new UserRole { UserId = p.Id, RoleId = roleId });
        }

        foreach (Guid branchId in p.BranchIds.Distinct())
        {
            identityDb.UserBranches.Add(new UserBranch { UserId = p.Id, BranchId = branchId });
        }

        await identityDb.SaveChangesAsync(ct);
        return new(true, false, conflict);
    }

    private async Task<SyncApplyResult> ApplyActivityAsync(ActivityPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(identityDb, ct);
        if (await identityDb.ActivityLog.IgnoreQueryFilters().AnyAsync(x => x.Id == p.Id, ct))
        {
            return new(false, false, false);
        }

        identityDb.ActivityLog.Add(new ActivityEntry
        {
            Id = p.Id,
            TenantId = p.TenantId,
            BranchId = p.BranchId,
            Action = p.Action,
            OccurredAt = p.OccurredAt,
            UserId = p.UserId,
            ApprovedBy = p.ApprovedBy,
            Amount = p.Amount,
            DocType = p.DocType,
            DocId = p.DocId,
            DocNumber = p.DocNumber,
            Details = p.Details,
            CreatedAt = p.CreatedAt,
            CreatedBy = p.CreatedBy,
            OriginNodeId = p.OriginNodeId,
        });
        await identityDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    // --- Catalog (shared) ---

    private async Task<SyncApplyResult> ApplyCategoryAsync(CategoryPayload p, bool isBootstrap, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(catalogDb, ct);
        var existing = await catalogDb.Categories.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == p.Id, ct);
        bool conflict = false;

        if (existing is not null && !isBootstrap)
        {
            var outcome = SyncConflictResolver.ResolveLww(p.UpdatedAt, p.OriginNodeId, existing.UpdatedAt, existing.OriginNodeId);
            if (outcome == LwwOutcome.ExistingWins)
            {
                if (existing.OriginNodeId != p.OriginNodeId)
                {
                    await LogConflictAsync(p.TenantId, "catalog.categories", p.Id,
                        SyncJson.Serialize(SyncPayloadMapper.ToPayload(existing)), SyncJson.Serialize(p),
                        existing.OriginNodeId, p.OriginNodeId, ct);
                    conflict = true;
                }

                return new(false, true, conflict);
            }

            if (existing.OriginNodeId != p.OriginNodeId)
            {
                await LogConflictAsync(p.TenantId, "catalog.categories", p.Id,
                    SyncJson.Serialize(p), SyncJson.Serialize(SyncPayloadMapper.ToPayload(existing)),
                    p.OriginNodeId, existing.OriginNodeId, ct);
                conflict = true;
            }
        }

        if (existing is null)
        {
            existing = new Category { Id = p.Id, TenantId = p.TenantId, NameAr = p.NameAr };
            catalogDb.Categories.Add(existing);
        }

        existing.TenantId = p.TenantId;
        existing.NameAr = p.NameAr;
        existing.NameEn = p.NameEn;
        existing.ParentId = p.ParentId;
        existing.Sort = p.Sort;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        await catalogDb.SaveChangesAsync(ct);
        return new(true, false, conflict);
    }

    private async Task<SyncApplyResult> ApplyProductAsync(ProductPayload p, bool isBootstrap, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(catalogDb, ct);
        var existing = await catalogDb.Products.IgnoreQueryFilters()
            .Include(x => x.Units)
            .Include(x => x.Barcodes)
            .FirstOrDefaultAsync(x => x.Id == p.Id, ct);
        bool conflict = false;

        if (existing is not null && !isBootstrap)
        {
            var outcome = SyncConflictResolver.ResolveLww(p.UpdatedAt, p.OriginNodeId, existing.UpdatedAt, existing.OriginNodeId);
            if (outcome == LwwOutcome.ExistingWins)
            {
                if (existing.OriginNodeId != p.OriginNodeId)
                {
                    await LogConflictAsync(p.TenantId, "catalog.products", p.Id,
                        SyncJson.Serialize(SyncPayloadMapper.ToPayload(existing, existing.Units, existing.Barcodes)),
                        SyncJson.Serialize(p), existing.OriginNodeId, p.OriginNodeId, ct);
                    conflict = true;
                }

                return new(false, true, conflict);
            }

            if (existing.OriginNodeId != p.OriginNodeId)
            {
                await LogConflictAsync(p.TenantId, "catalog.products", p.Id,
                    SyncJson.Serialize(p),
                    SyncJson.Serialize(SyncPayloadMapper.ToPayload(existing, existing.Units, existing.Barcodes)),
                    p.OriginNodeId, existing.OriginNodeId, ct);
                conflict = true;
            }
        }

        if (existing is null)
        {
            existing = new Product { Id = p.Id, TenantId = p.TenantId, Code = p.Code };
            catalogDb.Products.Add(existing);
        }

        existing.TenantId = p.TenantId;
        existing.MasterDrugId = p.MasterDrugId;
        existing.Code = p.Code;
        existing.NameAr = p.NameAr;
        existing.NameEn = p.NameEn;
        existing.GenericName = p.GenericName;
        existing.TherapeuticClass = p.TherapeuticClass;
        existing.Manufacturer = p.Manufacturer;
        existing.CategoryId = p.CategoryId;
        existing.ProductType = p.ProductType;
        existing.RequiresPrescription = p.RequiresPrescription;
        existing.IsReturnable = p.IsReturnable;
        existing.TrackExpiry = p.TrackExpiry;
        existing.TaxRate = p.TaxRate;
        existing.PriceUnitId = p.PriceUnitId;
        existing.DefaultSaleUnitId = p.DefaultSaleUnitId;
        existing.ReorderLevelBase = p.ReorderLevelBase;
        existing.IsActive = p.IsActive;
        existing.SearchText = p.SearchText;
        // Preserve local AlternativeSearchCount / LastAlternativeSearchedAt.
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        if (existing.Units.Count > 0) catalogDb.ProductUnits.RemoveRange(existing.Units);
        if (existing.Barcodes.Count > 0) catalogDb.ProductBarcodes.RemoveRange(existing.Barcodes);

        await catalogDb.SaveChangesAsync(ct);

        foreach (var u in p.Units)
        {
            catalogDb.ProductUnits.Add(new ProductUnit
            {
                Id = u.Id,
                TenantId = u.TenantId,
                ProductId = u.ProductId,
                Name = u.Name,
                Factor = u.Factor,
                IsBase = u.IsBase,
                IsSellable = u.IsSellable,
                IsPurchasable = u.IsPurchasable,
                Sort = u.Sort,
                CreatedAt = u.CreatedAt,
                CreatedBy = u.CreatedBy,
                UpdatedAt = u.UpdatedAt,
                UpdatedBy = u.UpdatedBy,
                IsDeleted = u.IsDeleted,
                OriginNodeId = u.OriginNodeId,
            });
        }

        foreach (var b in p.Barcodes)
        {
            catalogDb.ProductBarcodes.Add(new ProductBarcode
            {
                Id = b.Id,
                TenantId = b.TenantId,
                ProductId = b.ProductId,
                UnitId = b.UnitId,
                Barcode = b.Barcode,
                CreatedAt = b.CreatedAt,
                CreatedBy = b.CreatedBy,
                UpdatedAt = b.UpdatedAt,
                UpdatedBy = b.UpdatedBy,
                IsDeleted = b.IsDeleted,
                OriginNodeId = b.OriginNodeId,
            });
        }

        await catalogDb.SaveChangesAsync(ct);
        return new(true, false, conflict);
    }

    // --- Purchasing ---

    private async Task<SyncApplyResult> ApplySupplierAsync(SupplierPayload p, bool isBootstrap, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(purchasingDb, ct);
        var existing = await purchasingDb.Suppliers.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == p.Id, ct);
        bool conflict = false;

        if (existing is not null && !isBootstrap)
        {
            var outcome = SyncConflictResolver.ResolveLww(p.UpdatedAt, p.OriginNodeId, existing.UpdatedAt, existing.OriginNodeId);
            if (outcome == LwwOutcome.ExistingWins)
            {
                if (existing.OriginNodeId != p.OriginNodeId)
                {
                    await LogConflictAsync(p.TenantId, "purchasing.suppliers", p.Id,
                        SyncJson.Serialize(SyncPayloadMapper.ToPayload(existing)), SyncJson.Serialize(p),
                        existing.OriginNodeId, p.OriginNodeId, ct);
                    conflict = true;
                }

                return new(false, true, conflict);
            }

            if (existing.OriginNodeId != p.OriginNodeId)
            {
                await LogConflictAsync(p.TenantId, "purchasing.suppliers", p.Id,
                    SyncJson.Serialize(p), SyncJson.Serialize(SyncPayloadMapper.ToPayload(existing)),
                    p.OriginNodeId, existing.OriginNodeId, ct);
                conflict = true;
            }
        }

        if (existing is null)
        {
            existing = new Supplier { Id = p.Id, TenantId = p.TenantId, Name = p.Name };
            purchasingDb.Suppliers.Add(existing);
        }

        existing.TenantId = p.TenantId;
        existing.Name = p.Name;
        existing.Phone = p.Phone;
        existing.Address = p.Address;
        existing.ContactPerson = p.ContactPerson;
        existing.TaxRegNo = p.TaxRegNo;
        existing.PaymentTermsDays = p.PaymentTermsDays;
        existing.Notes = p.Notes;
        existing.IsActive = p.IsActive;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        await purchasingDb.SaveChangesAsync(ct);
        return new(true, false, conflict);
    }

    private async Task<SyncApplyResult> ApplyPurchaseOrderAsync(PurchaseOrderPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(purchasingDb, ct);
        var existing = await purchasingDb.PurchaseOrders.IgnoreQueryFilters()
            .Include(o => o.Lines)
            .FirstOrDefaultAsync(x => x.Id == p.Id, ct);
        if (existing is null)
        {
            existing = new PurchaseOrder { Id = p.Id, TenantId = p.TenantId, BranchId = p.BranchId, Number = p.Number };
            purchasingDb.PurchaseOrders.Add(existing);
        }

        existing.Number = p.Number;
        existing.SupplierId = p.SupplierId;
        existing.OrderDate = p.OrderDate;
        existing.ExpectedDate = p.ExpectedDate;
        existing.Status = p.Status;
        existing.EstimatedTotal = p.EstimatedTotal;
        existing.Notes = p.Notes;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        if (existing.Lines.Count > 0) purchasingDb.PurchaseOrderLines.RemoveRange(existing.Lines);
        foreach (var l in p.Lines)
        {
            purchasingDb.PurchaseOrderLines.Add(new PurchaseOrderLine
            {
                Id = l.Id,
                TenantId = l.TenantId,
                BranchId = l.BranchId,
                LineNo = l.LineNo,
                PurchaseOrderId = l.PurchaseOrderId,
                ProductId = l.ProductId,
                UnitId = l.UnitId,
                UnitFactor = l.UnitFactor,
                Qty = l.Qty,
                QtyBase = l.QtyBase,
                ReceivedQtyBase = l.ReceivedQtyBase,
                UnitCost = l.UnitCost,
            });
        }

        await purchasingDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    private async Task<SyncApplyResult> ApplyPurchaseInvoiceAsync(PurchaseInvoicePayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(purchasingDb, ct);
        var existing = await purchasingDb.PurchaseInvoices.IgnoreQueryFilters()
            .Include(i => i.Lines)
            .FirstOrDefaultAsync(x => x.Id == p.Id, ct);

        if (existing is null)
        {
            existing = new PurchaseInvoice { Id = p.Id, TenantId = p.TenantId, BranchId = p.BranchId, Number = p.Number };
            purchasingDb.PurchaseInvoices.Add(existing);
        }

        existing.TenantId = p.TenantId;
        existing.BranchId = p.BranchId;
        existing.Number = p.Number;
        existing.SupplierId = p.SupplierId;
        existing.SupplierInvoiceNo = p.SupplierInvoiceNo;
        existing.PurchaseOrderId = p.PurchaseOrderId;
        existing.InvoiceDate = p.InvoiceDate;
        existing.DueDate = p.DueDate;
        existing.Status = p.Status;
        existing.PaymentType = p.PaymentType;
        existing.Subtotal = p.Subtotal;
        existing.LinesDiscount = p.LinesDiscount;
        existing.InvoiceDiscount = p.InvoiceDiscount;
        existing.TaxTotal = p.TaxTotal;
        existing.Total = p.Total;
        existing.PaidAmount = p.PaidAmount;
        existing.PostedAt = p.PostedAt;
        existing.PostedBy = p.PostedBy;
        existing.Notes = p.Notes;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        if (existing.Lines.Count > 0) purchasingDb.PurchaseInvoiceLines.RemoveRange(existing.Lines);
        foreach (var l in p.Lines)
        {
            purchasingDb.PurchaseInvoiceLines.Add(new PurchaseInvoiceLine
            {
                Id = l.Id,
                TenantId = l.TenantId,
                BranchId = l.BranchId,
                LineNo = l.LineNo,
                PurchaseInvoiceId = l.PurchaseInvoiceId,
                ProductId = l.ProductId,
                UnitId = l.UnitId,
                UnitFactor = l.UnitFactor,
                Qty = l.Qty,
                BonusQty = l.BonusQty,
                UnitCost = l.UnitCost,
                DiscountPct = l.DiscountPct,
                DiscountAmount = l.DiscountAmount,
                TaxRate = l.TaxRate,
                LineTotal = l.LineTotal,
                BatchNo = l.BatchNo,
                ExpiryDate = l.ExpiryDate,
                SellPrice = l.SellPrice,
                BatchId = l.BatchId,
            });
        }

        await purchasingDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    private async Task<SyncApplyResult> ApplyPurchaseReturnAsync(PurchaseReturnPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(purchasingDb, ct);
        var existing = await purchasingDb.PurchaseReturns.IgnoreQueryFilters()
            .Include(r => r.Lines)
            .FirstOrDefaultAsync(x => x.Id == p.Id, ct);

        if (existing is null)
        {
            existing = new PurchaseReturn { Id = p.Id, TenantId = p.TenantId, BranchId = p.BranchId, Number = p.Number };
            purchasingDb.PurchaseReturns.Add(existing);
        }

        existing.TenantId = p.TenantId;
        existing.BranchId = p.BranchId;
        existing.Number = p.Number;
        existing.SupplierId = p.SupplierId;
        existing.OriginalInvoiceId = p.OriginalInvoiceId;
        existing.ReturnDate = p.ReturnDate;
        existing.Status = p.Status;
        existing.Total = p.Total;
        existing.Settlement = p.Settlement;
        existing.PostedAt = p.PostedAt;
        existing.PostedBy = p.PostedBy;
        existing.Notes = p.Notes;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        if (existing.Lines.Count > 0) purchasingDb.PurchaseReturnLines.RemoveRange(existing.Lines);
        foreach (var l in p.Lines)
        {
            purchasingDb.PurchaseReturnLines.Add(new PurchaseReturnLine
            {
                Id = l.Id,
                TenantId = l.TenantId,
                BranchId = l.BranchId,
                LineNo = l.LineNo,
                PurchaseReturnId = l.PurchaseReturnId,
                ProductId = l.ProductId,
                BatchId = l.BatchId,
                UnitId = l.UnitId,
                UnitFactor = l.UnitFactor,
                Qty = l.Qty,
                UnitCost = l.UnitCost,
                LineTotal = l.LineTotal,
                Reason = l.Reason,
            });
        }

        await purchasingDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    private async Task<SyncApplyResult> ApplySupplierPaymentAsync(SupplierPaymentPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(purchasingDb, ct);
        var existing = await purchasingDb.SupplierPayments.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == p.Id, ct);
        if (existing is null)
        {
            existing = new SupplierPayment { Id = p.Id, TenantId = p.TenantId, BranchId = p.BranchId, Number = p.Number };
            purchasingDb.SupplierPayments.Add(existing);
        }

        existing.TenantId = p.TenantId;
        existing.BranchId = p.BranchId;
        existing.Number = p.Number;
        existing.SupplierId = p.SupplierId;
        existing.Amount = p.Amount;
        existing.Method = p.Method;
        existing.Reference = p.Reference;
        existing.PaidAt = p.PaidAt;
        existing.ShiftId = p.ShiftId;
        existing.Notes = p.Notes;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        await purchasingDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    private async Task<SyncApplyResult> ApplySupplierLedgerAsync(SupplierLedgerPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(purchasingDb, ct);
        if (await purchasingDb.SupplierLedger.IgnoreQueryFilters().AnyAsync(x => x.Id == p.Id, ct))
        {
            return new(false, false, false);
        }

        purchasingDb.SupplierLedger.Add(new SupplierLedgerEntry
        {
            Id = p.Id,
            TenantId = p.TenantId,
            BranchId = p.BranchId,
            SupplierId = p.SupplierId,
            EntryType = p.EntryType,
            Amount = p.Amount,
            DocType = p.DocType,
            DocId = p.DocId,
            OccurredAt = p.OccurredAt,
            Note = p.Note,
            CreatedAt = p.CreatedAt,
            CreatedBy = p.CreatedBy,
            OriginNodeId = p.OriginNodeId,
        });
        await purchasingDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    // --- Inventory ---

    private async Task<SyncApplyResult> ApplyBatchAsync(BatchPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(inventoryDb, ct);
        var existing = await inventoryDb.Batches.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == p.Id, ct);
        if (existing is null)
        {
            existing = new Batch { Id = p.Id, TenantId = p.TenantId, BranchId = p.BranchId, ProductId = p.ProductId };
            inventoryDb.Batches.Add(existing);
        }

        existing.TenantId = p.TenantId;
        existing.BranchId = p.BranchId;
        existing.ProductId = p.ProductId;
        existing.BatchNo = p.BatchNo;
        existing.ExpiryDate = p.ExpiryDate;
        existing.SellPrice = p.SellPrice;
        existing.PriceUnitFactor = p.PriceUnitFactor;
        existing.UnitCostBase = p.UnitCostBase;
        existing.Source = p.Source;
        existing.FirstReceivedAt = p.FirstReceivedAt;
        existing.IsBlocked = p.IsBlocked;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        await inventoryDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    private async Task<SyncApplyResult> ApplyProductLocationAsync(ProductLocationPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(inventoryDb, ct);
        var existing = await inventoryDb.ProductLocations.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == p.Id, ct);
        if (existing is null)
        {
            existing = new ProductLocation { Id = p.Id, TenantId = p.TenantId, BranchId = p.BranchId, Shelf = p.Shelf };
            inventoryDb.ProductLocations.Add(existing);
        }

        existing.ProductId = p.ProductId;
        existing.Shelf = p.Shelf;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        await inventoryDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    private async Task<SyncApplyResult> ApplyPriceChangeAsync(PriceChangePayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(inventoryDb, ct);
        if (await inventoryDb.PriceChanges.IgnoreQueryFilters().AnyAsync(x => x.Id == p.Id, ct))
        {
            return new(false, false, false);
        }

        inventoryDb.PriceChanges.Add(new PriceChange
        {
            Id = p.Id,
            TenantId = p.TenantId,
            BranchId = p.BranchId,
            Number = p.Number,
            ChangedAt = p.ChangedAt,
            Reason = p.Reason,
            CreatedAt = p.CreatedAt,
            CreatedBy = p.CreatedBy,
            UpdatedAt = p.UpdatedAt,
            UpdatedBy = p.UpdatedBy,
            IsDeleted = p.IsDeleted,
            OriginNodeId = p.OriginNodeId,
            Lines = p.Lines.Select(l => new PriceChangeLine
            {
                Id = l.Id,
                TenantId = l.TenantId,
                BranchId = l.BranchId,
                LineNo = l.LineNo,
                PriceChangeId = l.PriceChangeId,
                ProductId = l.ProductId,
                BatchId = l.BatchId,
                OldPrice = l.OldPrice,
                NewPrice = l.NewPrice,
                PriceUnitFactor = l.PriceUnitFactor,
                QtyBase = l.QtyBase,
            }).ToList(),
        });
        await inventoryDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    private async Task<SyncApplyResult> ApplyStockCountAsync(StockCountPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(inventoryDb, ct);
        var existing = await inventoryDb.StockCounts.IgnoreQueryFilters()
            .Include(c => c.Lines)
            .FirstOrDefaultAsync(x => x.Id == p.Id, ct);

        if (existing is null)
        {
            existing = new StockCount { Id = p.Id, TenantId = p.TenantId, BranchId = p.BranchId, Number = p.Number };
            inventoryDb.StockCounts.Add(existing);
        }

        existing.TenantId = p.TenantId;
        existing.BranchId = p.BranchId;
        existing.Number = p.Number;
        existing.Scope = p.Scope;
        existing.CategoryId = p.CategoryId;
        existing.Shelf = p.Shelf;
        existing.Status = p.Status;
        existing.StartedAt = p.StartedAt;
        existing.PostedAt = p.PostedAt;
        existing.PostedBy = p.PostedBy;
        existing.Notes = p.Notes;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        if (existing.Lines.Count > 0) inventoryDb.StockCountLines.RemoveRange(existing.Lines);
        foreach (var l in p.Lines)
        {
            inventoryDb.StockCountLines.Add(new StockCountLine
            {
                Id = l.Id,
                TenantId = l.TenantId,
                BranchId = l.BranchId,
                LineNo = l.LineNo,
                CountId = l.CountId,
                ProductId = l.ProductId,
                BatchId = l.BatchId,
                SystemQtyBase = l.SystemQtyBase,
                CountedQtyBase = l.CountedQtyBase,
                DiffQtyBase = l.DiffQtyBase,
            });
        }

        await inventoryDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    private async Task<SyncApplyResult> ApplyStockAdjustmentAsync(StockAdjustmentPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(inventoryDb, ct);
        var existing = await inventoryDb.Adjustments.IgnoreQueryFilters()
            .Include(a => a.Lines)
            .FirstOrDefaultAsync(x => x.Id == p.Id, ct);

        if (existing is null)
        {
            existing = new StockAdjustment { Id = p.Id, TenantId = p.TenantId, BranchId = p.BranchId, Number = p.Number };
            inventoryDb.Adjustments.Add(existing);
        }

        existing.TenantId = p.TenantId;
        existing.BranchId = p.BranchId;
        existing.Number = p.Number;
        existing.Reason = p.Reason;
        existing.Status = p.Status;
        existing.PostedAt = p.PostedAt;
        existing.PostedBy = p.PostedBy;
        existing.Notes = p.Notes;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        if (existing.Lines.Count > 0) inventoryDb.AdjustmentLines.RemoveRange(existing.Lines);
        foreach (var l in p.Lines)
        {
            inventoryDb.AdjustmentLines.Add(new StockAdjustmentLine
            {
                Id = l.Id,
                TenantId = l.TenantId,
                BranchId = l.BranchId,
                LineNo = l.LineNo,
                AdjustmentId = l.AdjustmentId,
                ProductId = l.ProductId,
                BatchId = l.BatchId,
                QtyBase = l.QtyBase,
                UnitCostBase = l.UnitCostBase,
            });
        }

        await inventoryDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    private async Task<SyncApplyResult> ApplyStockMovementAsync(StockMovementPayload p, bool updateStockBalance, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(inventoryDb, ct);
        if (await inventoryDb.StockMovements.IgnoreQueryFilters().AnyAsync(x => x.Id == p.Id, ct))
        {
            return new(false, false, false);
        }

        inventoryDb.StockMovements.Add(new StockMovement
        {
            Id = p.Id,
            TenantId = p.TenantId,
            BranchId = p.BranchId,
            ProductId = p.ProductId,
            BatchId = p.BatchId,
            QtyBase = p.QtyBase,
            MovementType = p.MovementType,
            DocType = p.DocType,
            DocId = p.DocId,
            DocLineId = p.DocLineId,
            UnitCostBase = p.UnitCostBase,
            OccurredAt = p.OccurredAt,
            Note = p.Note,
            CreatedAt = p.CreatedAt,
            CreatedBy = p.CreatedBy,
            OriginNodeId = p.OriginNodeId,
        });

        await inventoryDb.SaveChangesAsync(ct);

        if (updateStockBalance)
        {
            await UpsertStockBalanceDeltaAsync(p, ct);
        }

        return new(true, false, false);
    }

    private async Task UpsertStockBalanceDeltaAsync(StockMovementPayload m, CancellationToken ct)
    {
        var conn = inventoryDb.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
        {
            await conn.OpenAsync(ct);
        }

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = sqlSession.CurrentTransaction ?? inventoryDb.Database.CurrentTransaction?.GetDbTransaction();
        cmd.CommandText = """
            MERGE [inventory].[stock_balances] WITH (HOLDLOCK) AS target
            USING (SELECT @branchId AS branch_id, @batchId AS batch_id) AS src
               ON target.branch_id = src.branch_id
              AND target.batch_id = src.batch_id
            WHEN MATCHED THEN
                UPDATE SET target.qty_base = target.qty_base + @qtyBase,
                           target.last_movement_at = CASE WHEN @occurredAt > target.last_movement_at THEN @occurredAt ELSE target.last_movement_at END
            WHEN NOT MATCHED THEN
                INSERT (branch_id, batch_id, tenant_id, product_id, qty_base, last_movement_at)
                VALUES (@branchId, @batchId, @tenantId, @productId, @qtyBase, @occurredAt);
            """;
        AddParam(cmd, "@branchId", m.BranchId);
        AddParam(cmd, "@batchId", m.BatchId);
        AddParam(cmd, "@tenantId", m.TenantId);
        AddParam(cmd, "@productId", m.ProductId);
        AddParam(cmd, "@qtyBase", m.QtyBase);
        AddParam(cmd, "@occurredAt", m.OccurredAt);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // --- Treasury ---

    private async Task<SyncApplyResult> ApplyShiftAsync(ShiftPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(treasuryDb, ct);
        var existing = await treasuryDb.Shifts.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == p.Id, ct);
        if (existing is null)
        {
            existing = new Shift { Id = p.Id, TenantId = p.TenantId, BranchId = p.BranchId, Number = p.Number };
            treasuryDb.Shifts.Add(existing);
        }

        existing.TenantId = p.TenantId;
        existing.BranchId = p.BranchId;
        existing.Number = p.Number;
        existing.UserId = p.UserId;
        existing.TerminalName = p.TerminalName;
        existing.OpenedAt = p.OpenedAt;
        existing.OpeningCash = p.OpeningCash;
        existing.ClosedAt = p.ClosedAt;
        existing.ClosedBy = p.ClosedBy;
        existing.ExpectedCash = p.ExpectedCash;
        existing.CountedCash = p.CountedCash;
        existing.Difference = p.Difference;
        existing.Status = p.Status;
        existing.Notes = p.Notes;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        await treasuryDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    private async Task<SyncApplyResult> ApplyCashMovementAsync(CashMovementPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(treasuryDb, ct);
        if (await treasuryDb.CashMovements.IgnoreQueryFilters().AnyAsync(x => x.Id == p.Id, ct))
        {
            return new(false, false, false);
        }

        treasuryDb.CashMovements.Add(new CashMovement
        {
            Id = p.Id,
            TenantId = p.TenantId,
            BranchId = p.BranchId,
            ShiftId = p.ShiftId,
            Type = p.Type,
            Method = p.Method,
            Amount = p.Amount,
            DocType = p.DocType,
            DocId = p.DocId,
            OccurredAt = p.OccurredAt,
            Note = p.Note,
            CreatedAt = p.CreatedAt,
            CreatedBy = p.CreatedBy,
            OriginNodeId = p.OriginNodeId,
        });
        await treasuryDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    // --- Customers ---

    private async Task<SyncApplyResult> ApplyCustomerAsync(CustomerPayload p, bool isBootstrap, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(customersDb, ct);
        var existing = await customersDb.Customers.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == p.Id, ct);
        bool conflict = false;

        if (existing is not null && !isBootstrap)
        {
            var outcome = SyncConflictResolver.ResolveLww(p.UpdatedAt, p.OriginNodeId, existing.UpdatedAt, existing.OriginNodeId);
            if (outcome == LwwOutcome.ExistingWins)
            {
                if (existing.OriginNodeId != p.OriginNodeId)
                {
                    await LogConflictAsync(p.TenantId, "customers.customers", p.Id,
                        SyncJson.Serialize(SyncPayloadMapper.ToPayload(existing)), SyncJson.Serialize(p),
                        existing.OriginNodeId, p.OriginNodeId, ct);
                    conflict = true;
                }

                return new(false, true, conflict);
            }

            if (existing.OriginNodeId != p.OriginNodeId)
            {
                await LogConflictAsync(p.TenantId, "customers.customers", p.Id,
                    SyncJson.Serialize(p), SyncJson.Serialize(SyncPayloadMapper.ToPayload(existing)),
                    p.OriginNodeId, existing.OriginNodeId, ct);
                conflict = true;
            }
        }

        if (existing is null)
        {
            existing = new Customer { Id = p.Id, TenantId = p.TenantId, Code = p.Code, Name = p.Name };
            customersDb.Customers.Add(existing);
        }

        existing.TenantId = p.TenantId;
        existing.Code = p.Code;
        existing.Name = p.Name;
        existing.Phone = p.Phone;
        existing.Phone2 = p.Phone2;
        existing.Address = p.Address;
        existing.AllowCredit = p.AllowCredit;
        existing.CreditLimit = p.CreditLimit;
        existing.Notes = p.Notes;
        existing.IsActive = p.IsActive;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        await customersDb.SaveChangesAsync(ct);
        return new(true, false, conflict);
    }

    private async Task<SyncApplyResult> ApplyCustomerPaymentAsync(CustomerPaymentPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(customersDb, ct);
        var existing = await customersDb.CustomerPayments.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == p.Id, ct);
        if (existing is null)
        {
            existing = new CustomerPayment
            {
                Id = p.Id,
                TenantId = p.TenantId,
                BranchId = p.BranchId,
                Number = p.Number,
                Method = p.Method,
            };
            customersDb.CustomerPayments.Add(existing);
        }

        existing.TenantId = p.TenantId;
        existing.BranchId = p.BranchId;
        existing.Number = p.Number;
        existing.CustomerId = p.CustomerId;
        existing.Amount = p.Amount;
        existing.Method = p.Method;
        existing.ReceivedAt = p.ReceivedAt;
        existing.ShiftId = p.ShiftId;
        existing.Notes = p.Notes;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        await customersDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    private async Task<SyncApplyResult> ApplyCustomerLedgerAsync(CustomerLedgerPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(customersDb, ct);
        if (await customersDb.CustomerLedger.IgnoreQueryFilters().AnyAsync(x => x.Id == p.Id, ct))
        {
            return new(false, false, false);
        }

        customersDb.CustomerLedger.Add(new CustomerLedgerEntry
        {
            Id = p.Id,
            TenantId = p.TenantId,
            BranchId = p.BranchId,
            CustomerId = p.CustomerId,
            EntryType = p.EntryType,
            Amount = p.Amount,
            DocType = p.DocType,
            DocId = p.DocId,
            OccurredAt = p.OccurredAt,
            Note = p.Note,
            CreatedAt = p.CreatedAt,
            CreatedBy = p.CreatedBy,
            OriginNodeId = p.OriginNodeId,
        });
        await customersDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    private async Task<SyncApplyResult> ApplyLoyaltyAsync(LoyaltyLedgerPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(customersDb, ct);
        if (await customersDb.LoyaltyLedger.IgnoreQueryFilters().AnyAsync(x => x.Id == p.Id, ct))
        {
            return new(false, false, false);
        }

        customersDb.LoyaltyLedger.Add(new LoyaltyEntry
        {
            Id = p.Id,
            TenantId = p.TenantId,
            BranchId = p.BranchId,
            CustomerId = p.CustomerId,
            EntryType = p.EntryType,
            Points = p.Points,
            Amount = p.Amount,
            DocType = p.DocType,
            DocId = p.DocId,
            OccurredAt = p.OccurredAt,
            Note = p.Note,
            CreatedAt = p.CreatedAt,
            CreatedBy = p.CreatedBy,
            OriginNodeId = p.OriginNodeId,
        });
        await customersDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    private async Task<SyncApplyResult> ApplyRefillAsync(CustomerRefillPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(customersDb, ct);
        var existing = await customersDb.Refills.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == p.Id, ct);
        if (existing is null)
        {
            existing = new CustomerRefill { Id = p.Id, TenantId = p.TenantId, BranchId = p.BranchId };
            customersDb.Refills.Add(existing);
        }

        existing.CustomerId = p.CustomerId;
        existing.ProductId = p.ProductId;
        existing.UnitId = p.UnitId;
        existing.UnitFactor = p.UnitFactor;
        existing.Qty = p.Qty;
        existing.QtyBase = p.QtyBase;
        existing.IntervalDays = p.IntervalDays;
        existing.NextDueOn = p.NextDueOn;
        existing.LastDispensedAt = p.LastDispensedAt;
        existing.LastRemindedAt = p.LastRemindedAt;
        existing.Note = p.Note;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        await customersDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    // --- Sales ---

    private async Task<SyncApplyResult> ApplyDeliveryOrderAsync(DeliveryOrderPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(salesDb, ct);
        var existing = await salesDb.DeliveryOrders.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == p.Id, ct);
        if (existing is null)
        {
            existing = new DeliveryOrder
            {
                Id = p.Id, TenantId = p.TenantId, BranchId = p.BranchId, InvoiceId = p.InvoiceId, Phone = p.Phone, Address = p.Address,
            };
            salesDb.DeliveryOrders.Add(existing);
        }

        existing.CustomerId = p.CustomerId;
        existing.ContactName = p.ContactName;
        existing.Phone = p.Phone;
        existing.Address = p.Address;
        existing.CourierName = p.CourierName;
        existing.DeliveryFee = p.DeliveryFee;
        existing.Status = p.Status;
        existing.Notes = p.Notes;
        existing.DispatchedAt = p.DispatchedAt;
        existing.ClosedAt = p.ClosedAt;
        existing.CollectedMethod = p.CollectedMethod;
        existing.CollectedAmount = p.CollectedAmount;
        existing.CollectedShiftId = p.CollectedShiftId;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        await salesDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    private async Task<SyncApplyResult> ApplySalesInvoiceAsync(SalesInvoicePayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(salesDb, ct);
        var existing = await salesDb.SalesInvoices.IgnoreQueryFilters()
            .Include(i => i.Lines)
            .FirstOrDefaultAsync(x => x.Id == p.Id, ct);

        if (existing is null)
        {
            existing = new SalesInvoice { Id = p.Id, TenantId = p.TenantId, BranchId = p.BranchId, Number = p.Number };
            salesDb.SalesInvoices.Add(existing);
        }

        existing.TenantId = p.TenantId;
        existing.BranchId = p.BranchId;
        existing.Number = p.Number;
        existing.ShiftId = p.ShiftId;
        existing.CashierId = p.CashierId;
        existing.CustomerId = p.CustomerId;
        existing.Source = p.Source;
        existing.IssuedAt = p.IssuedAt;
        existing.Subtotal = p.Subtotal;
        existing.DiscountTotal = p.DiscountTotal;
        existing.TaxTotal = p.TaxTotal;
        existing.Rounding = p.Rounding;
        existing.Total = p.Total;
        existing.PaidTotal = p.PaidTotal;
        existing.ChangeDue = p.ChangeDue;
        existing.Notes = p.Notes;
        existing.PrintedCount = p.PrintedCount;
        existing.EReceiptUuid = p.EReceiptUuid;
        existing.LoyaltyPointsEarned = p.LoyaltyPointsEarned;
        existing.LoyaltyPointsRedeemed = p.LoyaltyPointsRedeemed;
        existing.LoyaltyDiscount = p.LoyaltyDiscount;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        if (existing.Lines.Count > 0) salesDb.SalesInvoiceLines.RemoveRange(existing.Lines);
        await salesDb.SaveChangesAsync(ct);

        foreach (var l in p.Lines)
        {
            salesDb.SalesInvoiceLines.Add(new SalesInvoiceLine
            {
                Id = l.Id,
                TenantId = l.TenantId,
                BranchId = l.BranchId,
                LineNo = l.LineNo,
                InvoiceId = l.InvoiceId,
                ProductId = l.ProductId,
                BatchId = l.BatchId,
                UnitId = l.UnitId,
                UnitFactor = l.UnitFactor,
                Qty = l.Qty,
                QtyBase = l.QtyBase,
                UnitPrice = l.UnitPrice,
                DiscountAmount = l.DiscountAmount,
                TaxRate = l.TaxRate,
                TaxAmount = l.TaxAmount,
                LineTotal = l.LineTotal,
                UnitCostBase = l.UnitCostBase,
            });
        }

        await AddMissingPaymentsAsync(p.Payments, ct);
        await salesDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    /// <summary>Payments are append-only: insert the ones this node does not have yet.</summary>
    private async Task AddMissingPaymentsAsync(IReadOnlyList<SalePaymentPayload>? payments, CancellationToken ct)
    {
        if (payments is null || payments.Count == 0)
        {
            return;
        }

        var ids = payments.Select(p => p.Id).ToList();
        var existing = await salesDb.Payments.IgnoreQueryFilters()
            .Where(x => ids.Contains(x.Id))
            .Select(x => x.Id)
            .ToListAsync(ct);

        foreach (var pay in payments.Where(p => !existing.Contains(p.Id)))
        {
            salesDb.Payments.Add(new SalePayment
            {
                Id = pay.Id,
                TenantId = pay.TenantId,
                BranchId = pay.BranchId,
                InvoiceId = pay.InvoiceId,
                ReturnId = pay.ReturnId,
                Method = pay.Method,
                Amount = pay.Amount,
                Reference = pay.Reference,
                ShiftId = pay.ShiftId,
                CreatedAt = pay.CreatedAt,
                CreatedBy = pay.CreatedBy,
                OriginNodeId = pay.OriginNodeId,
            });
        }
    }

    private async Task<SyncApplyResult> ApplySalesReturnAsync(SalesReturnPayload p, CancellationToken ct)
    {
        await sqlSession.EnlistAsync(salesDb, ct);
        var existing = await salesDb.SalesReturns.IgnoreQueryFilters()
            .Include(r => r.Lines)
            .FirstOrDefaultAsync(x => x.Id == p.Id, ct);

        if (existing is null)
        {
            existing = new SalesReturn
            {
                Id = p.Id,
                TenantId = p.TenantId,
                BranchId = p.BranchId,
                Number = p.Number,
                RefundMethod = p.RefundMethod,
            };
            salesDb.SalesReturns.Add(existing);
        }

        existing.TenantId = p.TenantId;
        existing.BranchId = p.BranchId;
        existing.Number = p.Number;
        existing.OriginalInvoiceId = p.OriginalInvoiceId;
        existing.ShiftId = p.ShiftId;
        existing.CashierId = p.CashierId;
        existing.CustomerId = p.CustomerId;
        existing.IssuedAt = p.IssuedAt;
        existing.Total = p.Total;
        existing.RefundMethod = p.RefundMethod;
        existing.Reason = p.Reason;
        existing.CreatedAt = p.CreatedAt;
        existing.CreatedBy = p.CreatedBy;
        existing.UpdatedAt = p.UpdatedAt;
        existing.UpdatedBy = p.UpdatedBy;
        existing.IsDeleted = p.IsDeleted;
        existing.OriginNodeId = p.OriginNodeId;

        if (existing.Lines.Count > 0) salesDb.SalesReturnLines.RemoveRange(existing.Lines);
        await salesDb.SaveChangesAsync(ct);

        foreach (var l in p.Lines)
        {
            salesDb.SalesReturnLines.Add(new SalesReturnLine
            {
                Id = l.Id,
                TenantId = l.TenantId,
                BranchId = l.BranchId,
                LineNo = l.LineNo,
                ReturnId = l.ReturnId,
                OriginalLineId = l.OriginalLineId,
                ProductId = l.ProductId,
                BatchId = l.BatchId,
                UnitId = l.UnitId,
                UnitFactor = l.UnitFactor,
                Qty = l.Qty,
                QtyBase = l.QtyBase,
                UnitPrice = l.UnitPrice,
                LineTotal = l.LineTotal,
                UnitCostBase = l.UnitCostBase,
                Restock = l.Restock,
            });
        }

        await AddMissingPaymentsAsync(p.Payments, ct);
        await salesDb.SaveChangesAsync(ct);
        return new(true, false, false);
    }

    private async Task LogConflictAsync(
        Guid tenantId,
        string entity,
        Guid entityId,
        string winnerPayload,
        string loserPayload,
        Guid? winnerNodeId,
        Guid? loserNodeId,
        CancellationToken ct)
    {
        await sqlSession.EnlistAsync(syncDb, ct);
        syncDb.Conflicts.Add(new SyncConflict
        {
            Id = NewId.Next(clock.GetUtcNow()),
            TenantId = tenantId,
            Entity = entity,
            EntityId = entityId,
            WinnerPayload = winnerPayload,
            LoserPayload = loserPayload,
            WinnerNodeId = winnerNodeId,
            LoserNodeId = loserNodeId,
            DetectedAt = clock.GetUtcNow(),
        });
        await syncDb.SaveChangesAsync(ct);
    }

    private static void AddParam(System.Data.Common.DbCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value;
        cmd.Parameters.Add(p);
    }
}
