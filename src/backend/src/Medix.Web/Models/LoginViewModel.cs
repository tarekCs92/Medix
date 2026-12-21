using System.ComponentModel.DataAnnotations;

namespace Medix.Web.Models;

public sealed class LoginViewModel
{
    [Display(Name = "كود الصيدلية")]
    [StringLength(64, ErrorMessage = "{0} طويل جدًا")]
    public string? TenantCode { get; set; }

    [Display(Name = "اسم المستخدم")]
    [Required(ErrorMessage = "اكتب {0}")]
    [StringLength(64, ErrorMessage = "{0} طويل جدًا")]
    public string UserName { get; set; } = string.Empty;

    [Display(Name = "كلمة المرور")]
    [Required(ErrorMessage = "اكتب {0}")]
    [StringLength(128, ErrorMessage = "{0} طويلة جدًا")]
    [DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [Display(Name = "افتكرني على الجهاز ده")]
    public bool RememberMe { get; set; }

    public string? ReturnUrl { get; set; }

    /// <summary>Hidden on Edge: the branch server already knows its pharmacy.</summary>
    public bool AskTenantCode { get; set; } = true;

    /// <summary>Configured Medix:DefaultTenantCode, pre-filled and optional on submit.</summary>
    public string? DefaultTenantCode { get; set; }

    /// <summary>True on Edge when neither activation nor EdgeTenantId is configured yet.</summary>
    public bool NeedsEdgeActivation { get; set; }
}
