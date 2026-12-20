using System.ComponentModel.DataAnnotations;
using Medix.Modules.Platform.Domain;

namespace Medix.Web.Areas.Admin.Models;

public sealed class AdminLoginViewModel
{
    [Required(ErrorMessage = "اكتب اسم المستخدم")]
    [Display(Name = "اسم المستخدم")]
    public string UserName { get; set; } = string.Empty;

    [Required(ErrorMessage = "اكتب كلمة المرور")]
    [DataType(DataType.Password)]
    [Display(Name = "كلمة المرور")]
    public string Password { get; set; } = string.Empty;

    [Display(Name = "تذكرني")]
    public bool RememberMe { get; set; }

    public string? ReturnUrl { get; set; }
}

public sealed class PlanFormViewModel
{
    public Guid? Id { get; set; }

    [Required(ErrorMessage = "اكتب كود الباقة")]
    [Display(Name = "كود الباقة")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "اكتب الاسم بالعربي")]
    [Display(Name = "الاسم بالعربي")]
    public string NameAr { get; set; } = string.Empty;

    [Display(Name = "الاسم بالإنجليزي")]
    public string? NameEn { get; set; }

    [Display(Name = "الحد الأقصى للفروع (فاضي = غير محدود)")]
    public int? MaxBranches { get; set; }

    [Display(Name = "السعر الشهري للفرع")]
    public decimal MonthlyPricePerBranch { get; set; }

    [Display(Name = "المميزات (JSON)")]
    public string Features { get; set; } = "{}";

    [Display(Name = "نشطة")]
    public bool IsActive { get; set; } = true;
}

public sealed class CreateTenantViewModel
{
    [Required(ErrorMessage = "اكتب كود الصيدلية")]
    [Display(Name = "كود الصيدلية (Slug)")]
    public string Slug { get; set; } = string.Empty;

    [Required(ErrorMessage = "اكتب اسم الصيدلية")]
    [Display(Name = "الاسم بالعربي")]
    public string NameAr { get; set; } = string.Empty;

    [Display(Name = "الاسم بالإنجليزي")]
    public string? NameEn { get; set; }

    [Display(Name = "الاسم القانوني")]
    public string? LegalName { get; set; }

    [Display(Name = "رقم التسجيل الضريبي")]
    public string? TaxRegNo { get; set; }

    [Display(Name = "رقم السجل التجاري")]
    public string? CommercialRegNo { get; set; }

    [Display(Name = "التليفون")]
    public string? Phone { get; set; }

    [Display(Name = "البريد الإلكتروني")]
    public string? Email { get; set; }

    [Display(Name = "الحالة")]
    public string Status { get; set; } = TenantStatus.Trial;

    [Display(Name = "الباقة")]
    public Guid? PlanId { get; set; }

    [Display(Name = "عدد الفروع")]
    public int BranchesCount { get; set; } = 1;

    [Display(Name = "مدة الفترة التجريبية (أيام)")]
    public int TrialDays { get; set; } = 14;

    [Display(Name = "اسم مستخدم المالك")]
    public string? OwnerUserName { get; set; }

    [Display(Name = "اسم المالك")]
    public string? OwnerFullName { get; set; }

    [DataType(DataType.Password)]
    [Display(Name = "كلمة مرور المالك")]
    public string? OwnerPassword { get; set; }
}

public sealed class EditTenantViewModel
{
    public Guid Id { get; set; }
    public string Slug { get; set; } = string.Empty;

    [Required(ErrorMessage = "اكتب اسم الصيدلية")]
    [Display(Name = "الاسم بالعربي")]
    public string NameAr { get; set; } = string.Empty;

    [Display(Name = "الاسم بالإنجليزي")]
    public string? NameEn { get; set; }

    [Display(Name = "الاسم القانوني")]
    public string? LegalName { get; set; }

    [Display(Name = "رقم التسجيل الضريبي")]
    public string? TaxRegNo { get; set; }

    [Display(Name = "رقم السجل التجاري")]
    public string? CommercialRegNo { get; set; }

    [Display(Name = "التليفون")]
    public string? Phone { get; set; }

    [Display(Name = "البريد الإلكتروني")]
    public string? Email { get; set; }

    [Display(Name = "رابط الشعار")]
    public string? LogoUrl { get; set; }

    [Display(Name = "الحالة")]
    public string Status { get; set; } = TenantStatus.Trial;
}

public sealed class SubscriptionFormViewModel
{
    public Guid TenantId { get; set; }

    [Required]
    [Display(Name = "الباقة")]
    public Guid PlanId { get; set; }

    [Display(Name = "الحالة")]
    public string Status { get; set; } = SubscriptionStatus.Active;

    [Display(Name = "عدد الفروع")]
    public int BranchesCount { get; set; } = 1;

    [DataType(DataType.Date)]
    [Display(Name = "بداية الفترة")]
    public DateTime CurrentPeriodStart { get; set; } = DateTime.UtcNow.Date;

    [DataType(DataType.Date)]
    [Display(Name = "نهاية الفترة")]
    public DateTime CurrentPeriodEnd { get; set; } = DateTime.UtcNow.Date.AddMonths(1);

    [DataType(DataType.Date)]
    [Display(Name = "نهاية التجربة")]
    public DateTime? TrialEndsAt { get; set; }
}
