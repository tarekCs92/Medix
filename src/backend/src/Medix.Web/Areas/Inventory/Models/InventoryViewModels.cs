using System.ComponentModel.DataAnnotations;
using Medix.Modules.Inventory.Domain;

namespace Medix.Web.Areas.Inventory.Models;

public sealed class CreateAdjustmentViewModel
{
    [Required(ErrorMessage = "اختار التشغيلة")]
    [Display(Name = "التشغيلة")]
    public Guid BatchId { get; set; }

    [Required]
    [Display(Name = "السبب")]
    public string Reason { get; set; } = StockAdjustmentReason.Correction;

    [Required(ErrorMessage = "اكتب الكمية بالوحدة الأساسية")]
    [Display(Name = "الكمية (+ إضافة / − خصم)")]
    public int QtyBase { get; set; }

    [Display(Name = "ملاحظات")]
    public string? Notes { get; set; }
}

public sealed class StartStockCountViewModel
{
    [Required]
    [Display(Name = "نطاق الجرد")]
    public string Scope { get; set; } = StockCountScope.Full;

    [Display(Name = "التصنيف")]
    public Guid? CategoryId { get; set; }

    [Display(Name = "الرف")]
    public string? Shelf { get; set; }

    [Display(Name = "ملاحظات")]
    public string? Notes { get; set; }
}
