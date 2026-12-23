using Medix.Infrastructure.Persistence;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Customers.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Sales.Domain;
using Medix.Modules.Sales.Infrastructure;
using Medix.Modules.Treasury.Contracts;
using Medix.Modules.Treasury.Domain;
using Medix.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Medix.Modules.Sales.Features;

/// <summary><c>GoodsDue</c>: unpaid part of the invoice. <c>ToCollect</c>: that plus the fee, 0 once the order is closed.</summary>
public sealed record DeliveryItemDto(
    Guid Id,
    Guid InvoiceId,
    string InvoiceNumber,
    DateTimeOffset IssuedAt,
    decimal InvoiceTotal,
    Guid? CustomerId,
    string? ContactName,
    string Phone,
    string Address,
    string? CourierName,
    decimal DeliveryFee,
    string Status,
    decimal GoodsDue,
    decimal ToCollect,
    DateTimeOffset? DispatchedAt,
    DateTimeOffset? ClosedAt,
    string? CollectedMethod,
    decimal CollectedAmount,
    string? Notes,
    IReadOnlyList<string> ItemNames);

public sealed record CourierTotalDto(string Name, int Orders, decimal ToCollect);

public sealed record DeliveryBoardDto(IReadOnlyList<DeliveryItemDto> Items, IReadOnlyList<CourierTotalDto> Couriers);

public sealed record LastDeliveryDto(string? ContactName, string Phone, string Address);

public sealed record DispatchDeliveryRequest(string CourierName);

/// <summary>Method is null when there is nothing to collect (paid before, no fee).</summary>
public sealed record CollectDeliveryRequest(string? Method, decimal? ExpectedAmount = null);

public sealed record RefuseDeliveryRequest(string? Reason);

public sealed class ListDeliveriesHandler(
    SalesDbContext db, IBranchDirectory branches, ICatalogLookup catalog, ICustomerCreditService customers, TimeProvider clock)
{
    private const int MaxClosed = 300;

    /// <summary>Open orders whatever their age, or the ones closed in the period (today when it is not given).</summary>
    public async Task<DeliveryBoardDto> Handle(bool open, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(null, ct);
        if (branch is null)
        {
            return new DeliveryBoardDto([], []);
        }

        var query = db.DeliveryOrders.AsNoTracking().Where(d => d.BranchId == branch.Id);
        if (open)
        {
            query = query.Where(d => DeliveryStatus.Open.Contains(d.Status)).OrderBy(d => d.CreatedAt);
        }
        else
        {
            var last = to ?? CairoTime.Today(clock.GetUtcNow());
            var (startUtc, endUtc) = CairoTime.ToUtcRange(from ?? last, last);
            query = query.Where(d => d.ClosedAt >= startUtc && d.ClosedAt < endUtc).OrderByDescending(d => d.ClosedAt).Take(MaxClosed);
        }

        var orders = await query.ToListAsync(ct);
        var invoiceIds = orders.Select(o => o.InvoiceId).ToList();
        var invoices = await db.SalesInvoices.AsNoTracking()
            .Where(i => invoiceIds.Contains(i.Id))
            .Select(i => new
            {
                i.Id,
                i.Number,
                i.IssuedAt,
                i.Total,
                i.CustomerId,
                ProductIds = i.Lines.OrderBy(l => l.LineNo).Select(l => l.ProductId).ToList(),
            })
            .ToDictionaryAsync(i => i.Id, ct);
        var due = await DeliveryMoney.DueAsync(db, invoiceIds, ct);
        var products = await catalog.GetProductsByIdsAsync(invoices.Values.SelectMany(i => i.ProductIds).Distinct().ToList(), ct);
        var names = await customers.GetByIdsAsync(
            orders.Where(o => o.ContactName is null).Select(o => o.CustomerId).OfType<Guid>().Distinct().ToList(), ct);

        var items = orders.Where(o => invoices.ContainsKey(o.InvoiceId)).Select(o =>
        {
            var invoice = invoices[o.InvoiceId];
            decimal goodsDue = due.GetValueOrDefault(o.InvoiceId);
            return new DeliveryItemDto(
                o.Id, o.InvoiceId, invoice.Number, invoice.IssuedAt, invoice.Total, o.CustomerId,
                o.ContactName ?? (o.CustomerId is { } cid ? names.GetValueOrDefault(cid)?.Name : null),
                o.Phone, o.Address, o.CourierName, o.DeliveryFee, o.Status, goodsDue,
                o.IsOpen ? goodsDue + o.DeliveryFee : 0m,
                o.DispatchedAt, o.ClosedAt, o.CollectedMethod, o.CollectedAmount, o.Notes,
                invoice.ProductIds.Distinct().Select(id => products.GetValueOrDefault(id)?.NameAr).OfType<string>().ToList());
        }).ToList();

        return new DeliveryBoardDto(
            items,
            items.Where(i => i.Status == DeliveryStatus.Out)
                .GroupBy(i => i.CourierName ?? "-")
                .Select(g => new CourierTotalDto(g.Key, g.Count(), g.Sum(i => i.ToCollect)))
                .OrderByDescending(c => c.ToCollect).ToList());
    }

    /// <summary>Names used lately, so the same courier is not written two ways.</summary>
    public async Task<IReadOnlyList<string>> RecentCouriersAsync(CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(null, ct);
        return branch is null
            ? []
            : await db.DeliveryOrders.AsNoTracking()
                .Where(d => d.BranchId == branch.Id && d.CourierName != null)
                .GroupBy(d => d.CourierName!)
                .OrderByDescending(g => g.Max(d => d.CreatedAt))
                .Select(g => g.Key)
                .Take(15)
                .ToListAsync(ct);
    }

    /// <summary>Where the customer or phone got the last delivery.</summary>
    public async Task<LastDeliveryDto?> LastForAsync(Guid? customerId, string? phone, CancellationToken ct)
    {
        string number = phone?.Trim() ?? "";
        if (customerId is null && number.Length < 7)
        {
            return null;
        }

        var branch = await branches.ResolveBranchAsync(null, ct);
        return branch is null
            ? null
            : await db.DeliveryOrders.AsNoTracking()
                .Where(d => d.BranchId == branch.Id && (customerId != null ? d.CustomerId == customerId : d.Phone == number))
                .OrderByDescending(d => d.CreatedAt)
                .Select(d => new LastDeliveryDto(d.ContactName, d.Phone, d.Address))
                .FirstOrDefaultAsync(ct);
    }

    public async Task<int> CountOpenAsync(Guid branchId, CancellationToken ct) =>
        await db.DeliveryOrders.AsNoTracking().CountAsync(d => d.BranchId == branchId && DeliveryStatus.Open.Contains(d.Status), ct);
}

internal static class DeliveryMoney
{
    /// <summary>What is still unpaid of the goods, per invoice: sold on delivery, less collected, less refused goods.</summary>
    public static async Task<IReadOnlyDictionary<Guid, decimal>> DueAsync(
        SalesDbContext db, IReadOnlyCollection<Guid> invoiceIds, CancellationToken ct)
    {
        var sold = await db.Payments.AsNoTracking()
            .Where(p => p.Method == PaymentMethods.OnDelivery && p.InvoiceId != null && invoiceIds.Contains(p.InvoiceId.Value))
            .GroupBy(p => p.InvoiceId!.Value)
            .Select(g => new { g.Key, Total = g.Sum(p => p.Amount) })
            .ToDictionaryAsync(x => x.Key, x => x.Total, ct);
        var returned = await db.SalesReturns.AsNoTracking()
            .Where(r => r.RefundMethod == SalesRefundMethods.OnDelivery
                && r.OriginalInvoiceId != null && invoiceIds.Contains(r.OriginalInvoiceId.Value))
            .GroupBy(r => r.OriginalInvoiceId!.Value)
            .Select(g => new { g.Key, Total = g.Sum(r => r.Total) })
            .ToDictionaryAsync(x => x.Key, x => x.Total, ct);
        return sold.ToDictionary(x => x.Key, x => Math.Max(0m, x.Value - returned.GetValueOrDefault(x.Key)));
    }
}

public sealed class DispatchDeliveryHandler(SalesDbContext db, IBranchWriterGuard writerGuard, TimeProvider clock)
{
    /// <summary>Hands the order to a courier; calling it again changes the courier.</summary>
    public async Task<Result> Handle(Guid id, DispatchDeliveryRequest request, CancellationToken ct)
    {
        string courier = request.CourierName?.Trim() ?? "";
        if (courier.Length is 0 or > 100)
        {
            return Error.Validation("sales.courier_required", "اكتب اسم المندوب");
        }

        var order = await db.DeliveryOrders.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (order is null)
        {
            return Error.NotFound("sales.delivery_not_found", "طلب التوصيل غير موجود");
        }

        if (!order.IsOpen)
        {
            return Error.Conflict("sales.delivery_closed", "الطلب ده اتقفل خلاص");
        }

        await writerGuard.EnsureWriterAsync(order.BranchId, ct);
        order.CourierName = courier;
        order.Status = DeliveryStatus.Out;
        order.DispatchedAt ??= clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

public sealed class CollectDeliveryHandler(
    SalesDbContext db,
    ISharedSqlSession sqlSession,
    IBranchWriterGuard writerGuard,
    ITreasuryService treasury,
    ITenantContext context,
    TimeProvider clock)
{
    /// <summary>The order arrived: what the courier brought goes into the open shift of whoever receives it.</summary>
    public async Task<Result<decimal>> Handle(Guid id, CollectDeliveryRequest request, CancellationToken ct)
    {
        if (context.UserId is not { } userId)
        {
            return Error.Unauthorized("sales.unauthorized", "يجب تسجيل الدخول أولًا");
        }

        var found = await db.DeliveryOrders.AsNoTracking()
            .Where(d => d.Id == id)
            .Select(d => new { d.InvoiceId, d.BranchId })
            .FirstOrDefaultAsync(ct);
        if (found is null)
        {
            return Error.NotFound("sales.delivery_not_found", "طلب التوصيل غير موجود");
        }

        await writerGuard.EnsureWriterAsync(found.BranchId, ct);
        var shift = await treasury.GetOpenShiftAsync(found.BranchId, userId, ct);

        await using var tx = await sqlSession.BeginTransactionAsync(ct);
        await sqlSession.EnlistAsync(db, ct);
        await sqlSession.AcquireLockAsync(SqlLockNames.Invoice(found.InvoiceId), exclusive: true, ct);
        var order = await db.DeliveryOrders.FirstAsync(d => d.Id == id, ct);
        if (!order.IsOpen)
        {
            return Error.Conflict("sales.delivery_closed", "الطلب ده اتقفل خلاص");
        }

        var invoice = await db.SalesInvoices.AsNoTracking()
            .Where(i => i.Id == order.InvoiceId)
            .Select(i => new { i.Id, i.Number })
            .FirstAsync(ct);
        decimal goods = (await DeliveryMoney.DueAsync(db, [invoice.Id], ct)).GetValueOrDefault(invoice.Id);
        decimal total = goods + order.DeliveryFee;
        if (request.ExpectedAmount is { } expected && expected != total)
        {
            return Error.Conflict("sales.delivery_amount_changed", $"المبلغ المطلوب بقى {total:0.00}، حدّث الصفحة وراجع");
        }

        var now = clock.GetUtcNow();
        if (total > 0m)
        {
            if (!PaymentMethods.CashMovementMethods.Contains(request.Method))
            {
                return Error.Validation("sales.invalid_payment_method", "اختار المبلغ اتدفع إزاي");
            }

            if (shift is null)
            {
                return Error.Conflict("sales.no_open_shift", "افتح وردية الأول علشان المبلغ يدخل الدرج");
            }

            string method = request.Method!;
            var movements = new List<RecordCashMovementInput>();
            if (goods > 0m)
            {
                foreach (var (rowMethod, amount) in new[] { (PaymentMethods.OnDelivery, -goods), (method, goods) })
                {
                    db.Payments.Add(new SalePayment
                    {
                        BranchId = order.BranchId,
                        InvoiceId = invoice.Id,
                        Method = rowMethod,
                        Amount = amount,
                        ShiftId = shift.Id,
                    });
                }

                movements.Add(new RecordCashMovementInput(
                    order.BranchId, shift.Id, CashMovementTypes.Sale, method, goods, "sale", invoice.Id, now, invoice.Number));
            }

            if (order.DeliveryFee > 0m)
            {
                movements.Add(new RecordCashMovementInput(
                    order.BranchId, shift.Id, CashMovementTypes.Income, method, order.DeliveryFee,
                    "delivery", order.Id, now, $"رسوم توصيل {invoice.Number}"));
            }

            await treasury.RecordCashMovementsAsync(movements, ct);
            order.CollectedMethod = method;
            order.CollectedAmount = total;
            order.CollectedShiftId = shift.Id;
        }

        order.Status = DeliveryStatus.Delivered;
        order.DispatchedAt ??= now;
        order.ClosedAt = now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return total;
    }
}

public sealed class RefuseDeliveryHandler(
    SalesDbContext db, GetInvoiceReturnableLinesHandler returnable, CreateSalesReturnHandler createReturn, ITenantContext context)
{
    /// <summary>The customer refused everything: the goods go back to stock and nothing is left to collect.</summary>
    public async Task<Result<SalesReturnDetailDto>> Handle(Guid id, RefuseDeliveryRequest request, CancellationToken ct)
    {
        if (!context.HasPermission(Permissions.SalesReturn))
        {
            return Error.Forbidden("sales.return_forbidden", "لا تملك صلاحية تسجيل مرتجع");
        }

        var order = await db.DeliveryOrders.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, ct);
        if (order is null)
        {
            return Error.NotFound("sales.delivery_not_found", "طلب التوصيل غير موجود");
        }

        if (!order.IsOpen)
        {
            return Error.Conflict("sales.delivery_closed", "الطلب ده اتقفل خلاص");
        }

        var invoice = await returnable.Handle(order.InvoiceId, ct);
        if (!invoice.IsSuccess)
        {
            return invoice.Error!;
        }

        if (invoice.Value!.UnpaidDelivery <= 0m)
        {
            return Error.Conflict("sales.delivery_prepaid", "الطلب مدفوع مقدمًا. سجّل المرتجع من شاشة المرتجعات علشان تحدد الفلوس هترجع إزاي");
        }

        string reason = string.IsNullOrWhiteSpace(request.Reason) ? "العميل رفض الاستلام" : $"رفض الاستلام: {request.Reason.Trim()}";
        return await createReturn.Handle(
            new CreateSalesReturnRequest(
                order.BranchId, order.InvoiceId, null, SalesRefundMethods.OnDelivery, reason[..Math.Min(500, reason.Length)],
                invoice.Value.Lines
                    .Where(l => l.RemainingQtyBase > 0)
                    .Select(l => new CreateSalesReturnLineRequest(l.OriginalLineId, null, null, 0m, null, true, l.RemainingQtyBase))
                    .ToList()),
            ct);
    }
}
