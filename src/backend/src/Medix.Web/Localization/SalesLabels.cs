namespace Medix.Web.Localization;

/// <summary>Display names for payment and refund codes, shared by the sales screens.</summary>
public static class SalesLabels
{
    public static string PaymentMethod(IUiLocalizer l, string method) => method switch
    {
        "cash" => l.Pick("كاش", "Cash"),
        "card" => l.Pick("فيزا", "Card"),
        "wallet" => l.Pick("محفظة", "Wallet"),
        "credit" => l.Pick("آجل", "Credit"),
        "cod" => l.Pick("عند التسليم", "On delivery"),
        _ => method,
    };

    public static string RefundMethod(IUiLocalizer l, string method) =>
        method switch
        {
            "credit" => l.Pick("على حساب العميل", "Customer account"),
            "cod" => l.Pick("من المطلوب مع المندوب", "Off the delivery amount"),
            _ => PaymentMethod(l, method),
        };
}
