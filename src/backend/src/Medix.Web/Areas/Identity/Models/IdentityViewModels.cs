using System.ComponentModel.DataAnnotations;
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

    [Display(Name = "الإعدادات (JSON)")]
    public string Settings { get; set; } = Branch.DefaultSettings;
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

    [Display(Name = "الفرع الافتراضي")]
    public Guid? DefaultBranchId { get; set; }

    public List<Guid> RoleIds { get; set; } = [];
    public List<Guid> BranchIds { get; set; } = [];
}
