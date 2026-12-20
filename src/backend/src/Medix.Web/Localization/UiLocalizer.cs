using System.Globalization;

namespace Medix.Web.Localization;

public static class MedixCulture
{
    public const string CookieName = "medix.lang";
    public const string Arabic = "ar-EG";
    public const string English = "en-US";

    public static bool IsSupported(string? name) =>
        string.Equals(name, Arabic, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, English, StringComparison.OrdinalIgnoreCase);

    public static string Normalize(string? name) =>
        string.Equals(name, English, StringComparison.OrdinalIgnoreCase) ? English : Arabic;

    /// <summary>
    /// Uses Western digits (0-9) and "." decimal separator in both Arabic and English
    /// so typed prices and quantities parse identically everywhere.
    /// </summary>
    public static CultureInfo CreateCulture(string name)
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo(name).Clone();
        culture.NumberFormat = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        return culture;
    }
}

public interface IUiLocalizer
{
    bool IsRtl { get; }
    string Lang { get; }
    string Dir { get; }
    string CurrentCulture { get; }
    string AdminLteCssPath { get; }
    string Pick(string ar, string en);
    string TranslateError(string? code, string fallbackAr);
}

public sealed class UiLocalizer : IUiLocalizer
{
    public bool IsRtl => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ar", StringComparison.OrdinalIgnoreCase);
    public string Lang => IsRtl ? "ar" : "en";
    public string Dir => IsRtl ? "rtl" : "ltr";
    public string CurrentCulture => IsRtl ? MedixCulture.Arabic : MedixCulture.English;
    public string AdminLteCssPath => IsRtl ? "~/lib/admin-lte/css/adminlte.rtl.min.css" : "~/lib/admin-lte/css/adminlte.min.css";

    public string Pick(string ar, string en) => IsRtl ? ar : en;

    public string TranslateError(string? code, string fallbackAr)
    {
        if (IsRtl)
        {
            return fallbackAr;
        }

        return code switch
        {
            "identity.invalid_credentials" or "platform.invalid_credentials" => "Invalid sign-in credentials.",
            "identity.tenant_inactive" => "This pharmacy subscription is suspended.",
            "identity.locked_out" or "platform.locked_out" => "Account is temporarily locked due to repeated failed attempts. Please try again shortly.",
            _ => fallbackAr,
        };
    }
}
