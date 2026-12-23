using System.ComponentModel.DataAnnotations;
using Medix.Modules.Catalog.Contracts;
using Medix.Modules.Purchasing.Domain;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Medix.Web.Areas.Purchasing.Models;

public sealed class SupplierFormViewModel
{
    public Guid? Id { get; set; }

    [Required(ErrorMessage = "اكتب اسم الموزع")]
    [Display(Name = "اسم الموزع / الشركة")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "التليفون")]
    public string? Phone { get; set; }

    [Display(Name = "العنوان")]
    public string? Address { get; set; }

    [Display(Name = "اسم المندوب / المسؤول")]
    public string? ContactPerson { get; set; }

    [Display(Name = "رقم التسجيل الضريبي")]
    public string? TaxRegNo { get; set; }

    [Display(Name = "أيام الآجل")]
    public int? PaymentTermsDays { get; set; }

    [Display(Name = "ملاحظات")]
    public string? Notes { get; set; }

    [Display(Name = "رصيد افتتاحي (للموزع +)")]
    public decimal OpeningBalance { get; set; }

    [Display(Name = "نشط")]
    public bool IsActive { get; set; } = true;
}

public sealed class SupplierPaymentFormViewModel
{
    [Required(ErrorMessage = "اختار الموزع")]
    [Display(Name = "الموزع")]
    public Guid SupplierId { get; set; }

    [Required(ErrorMessage = "اكتب المبلغ")]
    [Range(0.01, 999999999, ErrorMessage = "المبلغ لازم يكون أكبر من صفر")]
    [Display(Name = "المبلغ")]
    public decimal Amount { get; set; }

    [Display(Name = "طريقة السداد")]
    public string Method { get; set; } = SupplierPaymentMethod.Cash;

    [Display(Name = "مرجع / رقم إيصال")]
    public string? Reference { get; set; }

    [Display(Name = "ملاحظات")]
    public string? Notes { get; set; }
}

public sealed class PurchaseInvoiceLineVm
{
    public Guid ProductId { get; set; }
    public string? ProductName { get; set; }
    public Guid UnitId { get; set; }
    public decimal Qty { get; set; } = 1;
    public decimal BonusQty { get; set; }
    public decimal UnitCost { get; set; }
    public decimal DiscountPct { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxRate { get; set; }
    public string? BatchNo { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public decimal SellPrice { get; set; }

    // Filled by the server for display, never posted back.
    [BindNever]
    public IReadOnlyList<ProductUnitInfo> Units { get; set; } = [];

    [BindNever]
    public int PriceUnitFactor { get; set; } = 1;

    [BindNever]
    public bool TrackExpiry { get; set; }
}

public sealed class PurchaseInvoiceFormViewModel
{
    public Guid? Id { get; set; }
    public string? Number { get; set; }

    [Required(ErrorMessage = "اختار الموزع")]
    [Display(Name = "الموزع")]
    public Guid SupplierId { get; set; }

    [Display(Name = "رقم فاتورة الموزع")]
    public string? SupplierInvoiceNo { get; set; }

    [Display(Name = "تاريخ الفاتورة")]
    public DateOnly InvoiceDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [Display(Name = "تاريخ الاستحقاق")]
    public DateOnly? DueDate { get; set; }

    [Display(Name = "طريقة الدفع")]
    public string PaymentType { get; set; } = PurchasePaymentType.Credit;

    [Display(Name = "خصم الفاتورة")]
    public decimal InvoiceDiscount { get; set; }

    [Display(Name = "المدفوع الآن")]
    public decimal PaidAmount { get; set; }

    [Display(Name = "ملاحظات")]
    public string? Notes { get; set; }

    public Guid? PurchaseOrderId { get; set; }

    [BindNever]
    public string? PurchaseOrderNumber { get; set; }

    public string SubmitAction { get; set; } = "draft";

    public List<PurchaseInvoiceLineVm> Lines { get; set; } = [];
}
