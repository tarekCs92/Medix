using Medix.Modules.Identity.Contracts;

namespace Medix.Web.Localization;

public static class ActivityLabels
{
    public static string Action(IUiLocalizer l, string action) => action switch
    {
        ActivityActions.SaleDiscount => l.Pick("خصم على فاتورة", "Sale discount"),
        ActivityActions.SalePriceOverride => l.Pick("تغيير سعر في البيع", "Price changed at the till"),
        ActivityActions.SaleReturn => l.Pick("مرتجع بيع", "Sales return"),
        ActivityActions.SaleReturnNoInvoice => l.Pick("مرتجع من غير فاتورة", "Return without an invoice"),
        ActivityActions.SaleReturnOutsidePolicy => l.Pick("مرتجع مخالف للسياسة", "Return outside the policy"),
        ActivityActions.CartCleared => l.Pick("مسح السلة", "Cart cleared"),
        ActivityActions.CartRestored => l.Pick("رجّع السلة بعد المسح", "Cart restored"),
        ActivityActions.HeldCartDeleted => l.Pick("حذف فاتورة معلقة", "Held cart deleted"),
        ActivityActions.DrawerOpened => l.Pick("فتح الدرج من غير بيع", "Drawer opened"),
        ActivityActions.StockAdjusted => l.Pick("تسوية مخزون", "Stock adjustment"),
        ActivityActions.StockCounted => l.Pick("ترحيل جرد", "Stock count"),
        ActivityActions.PriceChanged => l.Pick("تعديل أسعار", "Prices changed"),
        ActivityActions.LoyaltyAdjusted => l.Pick("تعديل نقاط عميل", "Points adjusted"),
        ActivityActions.PinFailed => l.Pick("PIN غلط", "Wrong PIN"),
        _ => action,
    };
}
