using System.Text;

namespace Medix.SharedKernel;

/// <summary>
/// Builds the normalized <c>search_text</c> used for Arabic/English search
/// (docs/database/README.md, "Arabic search"). Apply the same function to stored text and to queries.
/// </summary>
public static class ArabicText
{
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(text.Length);
        bool lastWasSpace = false;

        foreach (char raw in text.Trim())
        {
            char c = raw switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ى' => 'ي',
                'ة' => 'ه',
                'ؤ' => 'و',
                'ئ' => 'ي',
                >= '٠' and <= '٩' => (char)('0' + (raw - '٠')),
                >= '۰' and <= '۹' => (char)('0' + (raw - '۰')),
                _ => char.ToLowerInvariant(raw),
            };

            // Tashkeel (U+064B..U+0652), superscript alef (U+0670) and tatweel (U+0640) are dropped.
            if (c is >= '\u064B' and <= '\u0652' or '\u0670' or '\u0640')
            {
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (!lastWasSpace)
                {
                    sb.Append(' ');
                }

                lastWasSpace = true;
                continue;
            }

            sb.Append(c);
            lastWasSpace = false;
        }

        return sb.ToString();
    }

    /// <summary>Joins several fields into one normalized search string.</summary>
    public static string BuildSearchText(params string?[] parts) =>
        Normalize(string.Join(' ', parts.Where(p => !string.IsNullOrWhiteSpace(p))));
}
