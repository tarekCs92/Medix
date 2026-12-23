using System.Drawing.Printing;
using Medix.Web.Services;

namespace Medix.PrintAgent;

/// <summary>Product labels on a label printer: one page per label, sized to the roll.</summary>
public static class LabelRenderer
{
    public static void Print(PrintLabelsJob job, string? printerName)
    {
        var pages = job.Labels.SelectMany(l => Enumerable.Repeat(l, Math.Clamp(l.Copies, 1, 500))).ToList();
        if (pages.Count == 0)
        {
            return;
        }

        // Paper sizes are in hundredths of an inch.
        int width = (int)Math.Round(job.WidthMm / 0.254);
        int height = (int)Math.Round(job.HeightMm / 0.254);
        using var doc = new PrintDocument();
        doc.DocumentName = "Medix-Labels";
        doc.PrintController = new StandardPrintController();
        if (!string.IsNullOrWhiteSpace(printerName))
        {
            doc.PrinterSettings.PrinterName = printerName;
        }

        doc.DefaultPageSettings.PaperSize = new PaperSize("Medix label", width, height);
        doc.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
        int next = 0;
        doc.PrintPage += (_, e) =>
        {
            Draw(e.Graphics!, pages[next++], width, height);
            e.HasMorePages = next < pages.Count;
        };
        doc.Print();
    }

    private static void Draw(Graphics g, LabelPayload label, float width, float height)
    {
        const float pad = 4f;
        float inner = width - (2 * pad);
        using var nameFont = new Font("Tahoma", 7f, FontStyle.Bold);
        using var smallFont = new Font("Tahoma", 6f);
        using var priceFont = new Font("Tahoma", 8f, FontStyle.Bold);
        using var center = new StringFormat
        {
            Alignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.DirectionRightToLeft | StringFormatFlags.LineLimit,
        };

        float y = pad;
        void Text(string text, Font font, int lines)
        {
            float h = font.GetHeight(g) * lines;
            g.DrawString(text, font, Brushes.Black, new RectangleF(pad, y, inner, h + 1f), center);
            y += h;
        }

        Text(label.PharmacyName, smallFont, 1);
        Text(label.ProductName, nameFont, height >= 95 ? 2 : 1);
        float footer = priceFont.GetHeight(g) + 1f;
        if (label.Code is not null && Code128SvgGenerator.Widths(label.Code) is { } widths)
        {
            float codeHeight = smallFont.GetHeight(g);
            float barHeight = height - pad - footer - codeHeight - y - 2f;

            // Whole printer dots per bar, otherwise thermal heads blur narrow bars and scanners fail.
            float dot = 100f / g.DpiX;
            int modules = widths.Sum() + 20;
            int dots = Math.Max(1, (int)(width / dot / modules));
            float left = MathF.Round((width / dot - (modules * dots)) / 2f) + (10 * dots);
            y = MathF.Ceiling((y + 1f) / dot) * dot;
            for (int i = 0; i < widths.Count && barHeight > 0f; i++)
            {
                int w = widths[i] * dots;
                if (i % 2 == 0)
                {
                    g.FillRectangle(Brushes.Black, left * dot, y, w * dot, barHeight);
                }

                left += w;
            }

            y += Math.Max(0f, barHeight) + 1f;
            Text(label.Code, smallFont, 1);
        }

        if (label.Price is { } price)
        {
            y = height - pad - footer;
            Text($"{price:0.00} ج.م", priceFont, 1);
        }
    }
}
