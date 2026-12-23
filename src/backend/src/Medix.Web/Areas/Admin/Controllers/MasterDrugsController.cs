using Medix.Infrastructure.Auth;
using Medix.Infrastructure.Excel;
using Medix.Modules.Platform.Contracts;
using Medix.Modules.Platform.Features;
using Medix.SharedKernel;
using Medix.Web.Areas.Admin.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Medix.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Policy = MedixPolicies.PlatformAdmin, AuthenticationSchemes = MedixAuth.AdminCookieScheme)]
public sealed class MasterDrugsController(
    ListMasterDrugsHandler listDrugs,
    GetMasterDrugHandler getDrug,
    CreateMasterDrugHandler createDrug,
    UpdateMasterDrugHandler updateDrug,
    ImportMasterDrugsHandler importDrugs) : Controller
{
    public async Task<IActionResult> Index(string? search, string? productType, int page = 1, CancellationToken ct = default)
    {
        ViewBag.Search = search;
        ViewBag.ProductType = productType;
        return View(await listDrugs.Handle(search, productType, null, page, 30, ct));
    }

    [HttpGet]
    public IActionResult Create() => View("Form", new MasterDrugFormViewModel());

    [HttpPost]
    public async Task<IActionResult> Create(MasterDrugFormViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            EnsureDefaultRow(model);
            return View("Form", model);
        }

        var units = MapUnits(model.Units);
        var barcodes = MapBarcodes(model.Barcodes);

        var result = await createDrug.Handle(
            new CreateMasterDrugRequest(
                model.Code, model.TradeNameAr, model.TradeNameEn, model.GenericName,
                model.Strength, model.DosageForm, model.Manufacturer, model.PackDescription,
                units, model.OfficialPrice, model.ProductType, model.RequiresPrescription,
                model.EdaRegNo, model.IsActive, barcodes),
            ct);

        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            EnsureDefaultRow(model);
            return View("Form", model);
        }

        TempData["Success"] = "تمت إضافة الدواء للقاعدة المركزية.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var result = await getDrug.Handle(id, ct);
        if (!result.IsSuccess)
        {
            return NotFound();
        }

        var m = result.Value!;
        return View("Form", new MasterDrugFormViewModel
        {
            Id = m.Id,
            Code = m.Code,
            TradeNameAr = m.TradeNameAr,
            TradeNameEn = m.TradeNameEn,
            GenericName = m.GenericName,
            Strength = m.Strength,
            DosageForm = m.DosageForm,
            Manufacturer = m.Manufacturer,
            PackDescription = m.PackDescription,
            OfficialPrice = m.OfficialPrice,
            ProductType = m.ProductType,
            RequiresPrescription = m.RequiresPrescription,
            EdaRegNo = m.EdaRegNo,
            IsActive = m.IsActive,
            Units = m.Units.OrderByDescending(u => u.Factor).Select(u => new MasterDrugUnitInputVm { Name = u.Name, Factor = u.Factor }).ToList(),
            Barcodes = m.Barcodes.Select(b => new MasterDrugBarcodeInputVm { Barcode = b.Barcode, UnitFactor = b.UnitFactor }).ToList(),
        });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(Guid id, MasterDrugFormViewModel model, CancellationToken ct)
    {
        model.Id = id;
        if (!ModelState.IsValid)
        {
            EnsureDefaultRow(model);
            return View("Form", model);
        }

        var result = await updateDrug.Handle(
            id,
            new UpdateMasterDrugRequest(
                model.TradeNameAr, model.TradeNameEn, model.GenericName,
                model.Strength, model.DosageForm, model.Manufacturer, model.PackDescription,
                MapUnits(model.Units), model.OfficialPrice, model.ProductType,
                model.RequiresPrescription, model.EdaRegNo, model.IsActive, MapBarcodes(model.Barcodes)),
            ct);

        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            EnsureDefaultRow(model);
            return View("Form", model);
        }

        TempData["Success"] = "تم تحديث الدواء بنجاح.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public IActionResult Import() => View();

    [HttpPost]
    [RequestSizeLimit(ExcelRowReader.MaxImportBytes)]
    public async Task<IActionResult> Import(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            ViewBag.Error = "اختر ملف Excel (.xlsx) أو CSV.";
            return View();
        }

        await using var stream = file.OpenReadStream();
        var result = await importDrugs.Handle(stream, file.FileName, ct);
        if (!result.IsSuccess)
        {
            ViewBag.Error = result.Error!.Message;
            return View();
        }

        ViewBag.ImportResult = result.Value;
        return View();
    }

    [HttpGet]
    public IActionResult DownloadTemplate() =>
        File(
            MasterDrugTemplateGenerator.BuildXlsx(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "medix-master-drugs-template.xlsx");

    private static List<UnitTemplateItem> MapUnits(List<MasterDrugUnitInputVm>? input) =>
        (input ?? [])
            .Where(u => !string.IsNullOrWhiteSpace(u.Name))
            .Select(u => new UnitTemplateItem(u.Name.Trim(), u.Factor))
            .ToList();

    private static List<MasterDrugBarcodeInfo> MapBarcodes(List<MasterDrugBarcodeInputVm>? input) =>
        (input ?? [])
            .Where(b => !string.IsNullOrWhiteSpace(b.Barcode))
            .Select(b => new MasterDrugBarcodeInfo(b.Barcode.Trim(), b.UnitFactor))
            .ToList();

    private static void EnsureDefaultRow(MasterDrugFormViewModel model)
    {
        if (model.Units.Count == 0)
        {
            model.Units.Add(new MasterDrugUnitInputVm { Name = "علبة", Factor = 1 });
        }
    }
}
