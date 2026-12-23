using Medix.Infrastructure.Auth;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Inventory.Contracts;
using Medix.Modules.Platform.Contracts;
using Medix.SharedKernel;
using Medix.Web.Localization;
using Medix.Web.Printing;
using Medix.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Inventory.Controllers;

public sealed class LabelItem
{
    public Guid ProductId { get; set; }
    public int Copies { get; set; } = 1;
}

public sealed class PrintLabelsRequest
{
    public const int MaxLabels = 1000;

    public List<LabelItem> Items { get; set; } = [];
    public int WidthMm { get; set; } = 38;
    public int HeightMm { get; set; } = 25;
    public string? TerminalName { get; set; }
    public string? PrinterName { get; set; }

    public bool IsValid =>
        Items is { Count: > 0 } && Items.All(i => i.Copies is >= 1 and <= 500) && Items.Sum(i => i.Copies) <= MaxLabels
        && WidthMm is >= 20 and <= 110 && HeightMm is >= 10 and <= 100;
}

/// <summary>Shelf and pack labels with a barcode the sell screen understands, for items that have none.</summary>
[Area("Inventory")]
[HasPermission(Permissions.InventoryView)]
public sealed class LabelsController(
    ICatalogLookup catalog,
    IInventoryPoster inventory,
    IBranchDirectory branches,
    ITenantDirectory tenants,
    IPrintJobDispatcher printDispatcher,
    ITenantContext context,
    IUiLocalizer localizer) : Controller
{
    public IActionResult Index() => View();

    [HttpGet]
    public async Task<IActionResult> LookupProduct(string? q, CancellationToken ct) =>
        Json(string.IsNullOrWhiteSpace(q) ? [] : await catalog.QuickSearchAsync(q, 10, ct));

    [HttpGet]
    public async Task<IActionResult> Terminals(CancellationToken ct)
    {
        var branch = await branches.ResolveBranchAsync(null, ct);
        return Json(context.TenantId is { } tid ? printDispatcher.ListTerminals(tid, branch?.Id) : []);
    }

    /// <summary>Labels as a page for the browser's own print dialog.</summary>
    [HttpPost]
    public async Task<IActionResult> Print(PrintLabelsRequest request, CancellationToken ct)
    {
        if (!request.IsValid)
        {
            return BadRequest(localizer.Pick("راجع الأصناف والعدد والمقاس.", "Check the items, copies and size."));
        }

        ViewBag.WidthMm = request.WidthMm;
        ViewBag.HeightMm = request.HeightMm;
        return View(await BuildAsync(request, ct));
    }

    [HttpPost]
    public async Task<IActionResult> PrintToAgent([FromBody] PrintLabelsRequest? request, CancellationToken ct)
    {
        if (request is not { IsValid: true } || string.IsNullOrWhiteSpace(request.TerminalName))
        {
            return BadRequest(new { error = localizer.Pick("راجع الأصناف والعدد والمقاس.", "Check the items, copies and size.") });
        }

        if (context.TenantId is not { } tid)
        {
            return Unauthorized();
        }

        var branch = await branches.ResolveBranchAsync(null, ct);
        var result = await printDispatcher.DispatchLabelsAsync(
            tid, branch?.Id, request.TerminalName, request.PrinterName, request.WidthMm, request.HeightMm, await BuildAsync(request, ct), ct);
        return result.IsSuccess ? NoContent() : NotFound(new { error = result.Error!.Message });
    }

    private async Task<IReadOnlyList<ProductLabel>> BuildAsync(PrintLabelsRequest request, CancellationToken ct)
    {
        var ids = request.Items.Select(i => i.ProductId).Distinct().ToList();
        var products = await catalog.GetProductsByIdsAsync(ids, ct);
        var barcodes = await catalog.GetPrimaryBarcodesAsync(ids, ct);
        var branch = await branches.ResolveBranchAsync(null, ct);
        var batches = branch is null
            ? new Dictionary<Guid, IReadOnlyList<BatchInfo>>()
            : await inventory.ListRecentBatchesAsync(branch.Id, ids, 1, ct);
        string pharmacy = context.TenantId is { } tid ? (await tenants.FindByIdAsync(tid, ct))?.NameAr ?? "" : "";

        return request.Items.Where(i => products.ContainsKey(i.ProductId)).Select(i =>
        {
            var p = products[i.ProductId];
            decimal? price = batches.TryGetValue(p.Id, out var last) && last.Count > 0 ? last[0].SellPrice : p.OfficialPrice;

            // The shorter text gives wider bars, and the sell screen finds a product by either one.
            string? code = new[] { p.Code, barcodes.GetValueOrDefault(p.Id) }
                .Where(c => c is not null && Code128SvgGenerator.Encode(c) is not null)
                .OrderBy(c => c!.Length)
                .FirstOrDefault();
            return new ProductLabel(pharmacy, p.NameAr, price, code, i.Copies);
        }).ToList();
    }
}
