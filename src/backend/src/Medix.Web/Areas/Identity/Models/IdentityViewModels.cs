using System.ComponentModel.DataAnnotations;
using Medix.Modules.Identity.Contracts;
using Medix.Modules.Identity.Domain;

namespace Medix.Web.Areas.Identity.Models;

public sealed class BranchFormViewModel
{
    public Guid? Id { get; set; }

    [Required(ErrorMessage = "اكتب كود الفرع")]
    [Display(Name = "كود الفرع")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "اكتب اسم الفرع")]
    [Display(Name = "اسم الفرع")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "العنوان")]
    public string? Address { get; set; }

    [Display(Name = "المدينة")]
    public string? City { get; set; }

    [Display(Name = "المنطقة")]
    public string? Area { get; set; }

    [Display(Name = "التليفون")]
    public string? Phone { get; set; }

    [Display(Name = "وضع التشغيل")]
    public string OperationMode { get; set; } = BranchOperationMode.Edge;

    [Display(Name = "الفرع الرئيسي")]
    public bool IsMain { get; set; }

    [Display(Name = "نشط")]
    public bool IsActive { get; set; } = true;

    /// <summary>Stored settings, posted back so keys this screen does not show are kept.</summary>
    public string Settings { get; set; } = Branch.DefaultSettings;

    [Range(0, 730, ErrorMessage = "عدد الأيام غير صحيح")]
    [Display(Name = "تنبيه الصلاحية قبل (يوم)")]
    public int NearExpiryDays { get; set; } = 60;

    [Range(0, 5, ErrorMessage = "التقريب من 0 لـ 5 جنيه")]
    [Display(Name = "تقريب السعر لأقرب (ج.م)")]
    public decimal PriceRounding { get; set; } = 0.25m;

    [Display(Name = "السماح بالبيع والرصيد صفر")]
    public bool AllowNegativeStock { get; set; }

    [Range(0, 100, ErrorMessage = "النسبة من 0 لـ 100")]
    [Display(Name = "أقصى خصم للكاشير (%)")]
    public decimal MaxCashierDiscountPercent { get; set; } = 10m;

    [Range(0, 365, ErrorMessage = "عدد الأيام غير صحيح")]
    [Display(Name = "مدة المرتجع (يوم)")]
    public int ReturnDays { get; set; }

    [Range(0, 100000, ErrorMessage = "المبلغ غير صحيح")]
    [Display(Name = "نقطة لكل كام جنيه")]
    public decimal LoyaltyEarnPer { get; set; }

    [Range(0, 1000, ErrorMessage = "القيمة غير صحيحة")]
    [Display(Name = "قيمة النقطة (ج.م)")]
    public decimal LoyaltyPointValue { get; set; }

    [Range(0, 1000000, ErrorMessage = "العدد غير صحيح")]
    [Display(Name = "أقل عدد نقط للاستبدال")]
    public int LoyaltyMinRedeem { get; set; }

    [Range(0, 10000, ErrorMessage = "المبلغ غير صحيح")]
    [Display(Name = "رسوم التوصيل (ج.م)")]
    public decimal DeliveryFee { get; set; }

    [StringLength(200)]
    [Display(Name = "سطر أعلى الإيصال")]
    public string? ReceiptHeader { get; set; }

    [StringLength(200)]
    [Display(Name = "سطر أسفل الإيصال")]
    public string? ReceiptFooter { get; set; }

    public void LoadSettings(string? json)
    {
        var s = BranchSettings.Parse(json);
        Settings = json ?? "{}";
        NearExpiryDays = s.NearExpiryDays;
        PriceRounding = s.PriceRounding;
        AllowNegativeStock = s.AllowNegativeStock;
        MaxCashierDiscountPercent = s.MaxCashierDiscountPercent;
        ReturnDays = s.ReturnDays;
        LoyaltyEarnPer = s.LoyaltyEarnPer;
        LoyaltyPointValue = s.LoyaltyPointValue;
        LoyaltyMinRedeem = s.LoyaltyMinRedeem;
        DeliveryFee = s.DeliveryFee;
        ReceiptHeader = s.ReceiptHeader;
        ReceiptFooter = s.ReceiptFooter;
    }

    public string BuildSettings() => new BranchSettings(
        NearExpiryDays, PriceRounding, AllowNegativeStock, MaxCashierDiscountPercent,
        string.IsNullOrWhiteSpace(ReceiptHeader) ? null : ReceiptHeader.Trim(),
        string.IsNullOrWhiteSpace(ReceiptFooter) ? null : ReceiptFooter.Trim(),
        ReturnDays, LoyaltyEarnPer, LoyaltyPointValue, LoyaltyMinRedeem, DeliveryFee).MergeInto(Settings);
}

public sealed class RoleFormViewModel
{
    public Guid? Id { get; set; }

    [Required(ErrorMessage = "اكتب اسم الدور")]
    [Display(Name = "اسم الدور")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "الوصف")]
    public string? Description { get; set; }

    public bool IsSystem { get; set; }

    public List<string> Permissions { get; set; } = [];
}

public sealed class CreateUserViewModel
{
    [Required(ErrorMessage = "اكتب اسم المستخدم")]
    [Display(Name = "اسم المستخدم")]
    public string UserName { get; set; } = string.Empty;

    [Required(ErrorMessage = "اكتب الاسم الكامل")]
    [Display(Name = "الاسم الكامل")]
    public string FullName { get; set; } = string.Empty;

    [Display(Name = "التليفون")]
    public string? Phone { get; set; }

    [Required(ErrorMessage = "اكتب كلمة المرور")]
    [MinLength(8, ErrorMessage = "كلمة المرور لازم تكون 8 حروف على الأقل")]
    [DataType(DataType.Password)]
    [Display(Name = "كلمة المرور")]
    public string Password { get; set; } = string.Empty;

    [Display(Name = "مالك الصيدلية (كل الصلاحيات)")]
    public bool IsOwner { get; set; }

    [Display(Name = "الفرع الافتراضي")]
    public Guid? DefaultBranchId { get; set; }

    public List<Guid> RoleIds { get; set; } = [];
    public List<Guid> BranchIds { get; set; } = [];
}

public sealed class EditUserViewModel
{
    public Guid Id { get; set; }
    public string UserName { get; set; } = string.Empty;

    [Required(ErrorMessage = "اكتب الاسم الكامل")]
    [Display(Name = "الاسم الكامل")]
    public string FullName { get; set; } = string.Empty;

    [Display(Name = "التليفون")]
    public string? Phone { get; set; }

    [Display(Name = "مالك الصيدلية (كل الصلاحيات)")]
    public bool IsOwner { get; set; }

    [Display(Name = "نشط")]
    public bool IsActive { get; set; } = true;

    public bool HasPin { get; set; }

    [Display(Name = "الفرع الافتراضي")]
    public Guid? DefaultBranchId { get; set; }

    public List<Guid> RoleIds { get; set; } = [];
    public List<Guid> BranchIds { get; set; } = [];
}
