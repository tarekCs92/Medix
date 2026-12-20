namespace Medix.Modules.Inventory.Domain;

public sealed record FefoCandidate(
    Guid BatchId,
    string BatchNo,
    DateOnly? ExpiryDate,
    decimal SellPrice,
    int PriceUnitFactor,
    decimal UnitCostBase,
    int AvailableQtyBase,
    bool IsBlocked);

public sealed record FefoAllocation(
    Guid BatchId,
    string BatchNo,
    DateOnly? ExpiryDate,
    decimal SellPrice,
    int PriceUnitFactor,
    decimal UnitCostBase,
    int QtyBase);

public sealed record FefoAllocationResult(
    bool Succeeded,
    IReadOnlyList<FefoAllocation> Allocations,
    int ShortfallBase,
    string? ErrorCode,
    string? ErrorMessage)
{
    public static FefoAllocationResult Ok(IReadOnlyList<FefoAllocation> allocations) =>
        new(true, allocations, 0, null, null);

    public static FefoAllocationResult Fail(int shortfallBase, string code, string message) =>
        new(false, [], shortfallBase, code, message);
}

/// <summary>Pure FEFO (First Expired, First Out) batch selector for POS sales.</summary>
public static class FefoAllocator
{
    public static FefoAllocationResult Allocate(
        IEnumerable<FefoCandidate> candidates,
        int requestedQtyBase,
        DateOnly today,
        bool allowNegativeStock,
        Guid? preferredBatchId = null)
    {
        if (requestedQtyBase <= 0)
        {
            return FefoAllocationResult.Fail(0, "inventory.invalid_qty", "الكمية المطلوبة يجب أن تكون أكبر من صفر");
        }

        var eligible = candidates
            .Where(c => !c.IsBlocked && (c.ExpiryDate is null || c.ExpiryDate.Value >= today))
            .OrderByDescending(c => preferredBatchId.HasValue && c.BatchId == preferredBatchId.Value)
            .ThenBy(c => c.ExpiryDate is null ? 1 : 0)
            .ThenBy(c => c.ExpiryDate ?? DateOnly.MaxValue)
            .ThenBy(c => c.BatchNo, StringComparer.Ordinal)
            .ThenBy(c => c.BatchId)
            .ToList();

        if (eligible.Count == 0)
        {
            return FefoAllocationResult.Fail(
                requestedQtyBase,
                "inventory.no_sellable_batch",
                "لا توجد تشغيلة صالحة وغير محظورة للبيع لهذا الصنف");
        }

        var allocations = new List<FefoAllocation>();
        int remaining = requestedQtyBase;

        foreach (var batch in eligible)
        {
            if (remaining <= 0)
            {
                break;
            }

            if (batch.AvailableQtyBase <= 0)
            {
                continue;
            }

            int take = Math.Min(batch.AvailableQtyBase, remaining);
            allocations.Add(new FefoAllocation(
                batch.BatchId,
                batch.BatchNo,
                batch.ExpiryDate,
                batch.SellPrice,
                Math.Max(1, batch.PriceUnitFactor),
                batch.UnitCostBase,
                take));
            remaining -= take;
        }

        if (remaining > 0)
        {
            if (!allowNegativeStock)
            {
                return FefoAllocationResult.Fail(
                    remaining,
                    "inventory.insufficient_stock",
                    $"الرصيد المتاح غير كافٍ (ناقص {remaining} وحدة صغرى)");
            }

            var target = eligible[^1];
            int existingIdx = allocations.FindIndex(a => a.BatchId == target.BatchId);
            if (existingIdx >= 0)
            {
                var existing = allocations[existingIdx];
                allocations[existingIdx] = existing with { QtyBase = existing.QtyBase + remaining };
            }
            else
            {
                allocations.Add(new FefoAllocation(
                    target.BatchId,
                    target.BatchNo,
                    target.ExpiryDate,
                    target.SellPrice,
                    Math.Max(1, target.PriceUnitFactor),
                    target.UnitCostBase,
                    remaining));
            }
        }

        return FefoAllocationResult.Ok(allocations);
    }
}
