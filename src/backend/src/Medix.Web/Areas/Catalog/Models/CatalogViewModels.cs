using System.ComponentModel.DataAnnotations;
using Medix.SharedKernel;

namespace Medix.Web.Areas.Catalog.Models;

public sealed class CategoryFormViewModel
{
    public Guid? Id { get; set; }

    [Required(ErrorMessage = "اكتب اسم التصنيف بالعربي")]
    [Display(Name = "الاسم بالعربي")]
    public string NameAr { get; set; } = string.Empty;

    [Display(Name = "الاسم بالإنجليزي")]
    public string? NameEn { get; set; }

    [Display(Name = "التصنيف الأب")]
    public Guid? ParentId { get; set; }

    [Display(Name = "الترتيب")]
    public int Sort { get; set; }
}

public sealed class ProductUnitFormVm
{
    public string Name { get; set; } = string.Empty;
    public int Factor { get; set; } = 1;
    public bool IsSellable { get; set; } = true;
    public bool IsPurchasable { get; set; } = true;
}

public sealed class ProductBarcodeFormVm
{
    public string Barcode { get; set; } = string.Empty;
    public int UnitFactor { get; set; } = 1;
}

public sealed class ProductFormViewModel
{
    public Guid? Id { get; set; }
    public Guid? MasterDrugId { get; set; }

    [Required(ErrorMessage = "اكتب كود الصنف")]
    [Display(Name = "الكود")]
    public string Code { get; set; } = string.Empty;

    [Display(Name = "الاسم بالعربي")]
    public string? NameAr { get; set; }

    [Display(Name = "الاسم بالإنجليزي")]
    public string? NameEn { get; set; }

    [Display(Name = "المادة الفعالة (Generic)")]
    public string? GenericName { get; set; }

    [Display(Name = "الشركة المصنعة")]
    public string? Manufacturer { get; set; }

    [Display(Name = "التصنيف")]
    public Guid? CategoryId { get; set; }

    [Display(Name = "النوع")]
    public string ProductType { get; set; } = ProductTypes.Drug;

    [Display(Name = "يحتاج روشتة")]
    public bool RequiresPrescription { get; set; }

    [Display(Name = "تتبع الصلاحية")]
    public bool TrackExpiry { get; set; } = true;

    [Display(Name = "يقبل المرتجع")]
    public bool IsReturnable { get; set; } = true;

    [Display(Name = "نسبة الضريبة (%)")]
    public decimal TaxRate { get; set; }

    [Display(Name = "حد الطلب (بالوحدة الأساسية)")]
    public int ReorderLevelBase { get; set; }

    [Display(Name = "معامل وحدة السعر")]
    public int? PriceUnitFactor { get; set; }

    [Display(Name = "معامل وحدة البيع الافتراضية")]
    public int? DefaultSaleUnitFactor { get; set; }

    [Display(Name = "نشط")]
    public bool IsActive { get; set; } = true;

    public List<ProductUnitFormVm> Units { get; set; } = [new() { Name = "علبة", Factor = 1 }];
    public List<ProductBarcodeFormVm> Barcodes { get; set; } = [];
}
