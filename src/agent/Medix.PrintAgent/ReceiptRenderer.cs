using System.Drawing.Printing;
using Medix.Web.Services;

namespace Medix.PrintAgent;

/// <summary>Renders 80mm Arabic RTL receipts silently via Windows GDI+ PrintDocument.</summary>
public static class ReceiptRenderer
{
    // The Windows zone follows Egyptian summer time.
    private static readonly TimeZoneInfo CairoZone = TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time");

    public static void Print(ReceiptPayload receipt, string? printerName)
    {
        using var doc = new PrintDocument();
        doc.DocumentName = $"Medix-{receipt.Number}";
        doc.PrintController = new StandardPrintController();

        if (!string.IsNullOrWhiteSpace(printerName))
        {
            doc.PrinterSettings.PrinterName = printerName;
        }

        // 80mm thermal width (~283 hundredths of an inch usable).
        doc.DefaultPageSettings.Margins = new Margins(8, 8, 8, 8);

        doc.PrintPage += (_, e) =>
        {
            if (e.Graphics is null)
            {
                return;
            }

            DrawReceipt(e.Graphics, receipt, e.MarginBounds.Width > 0 ? e.MarginBounds.Width : 270);
            e.HasMorePages = false;
        };

        doc.Print();
    }

    public static ReceiptPayload CreateSampleReceipt(string terminalName) =>
        new(
            Guid.Empty,
            "TEST-000001",
            DateTimeOffset.Now,
            "صيدلية تجريبية",
            "Demo Pharmacy",
            "الفرع الرئيسي",
            "B01",
            "القاهرة",
            "01000000000",
            terminalName,
            [
                new("بنادول إكسترا", "Panadol Extra", "علبة", 1, 55.00m, 0m, 55.00m, "2027-06-30", "B100"),
            ],
            55.00m, 0m, 0m, 0m, 55.00m, 100.00m, 45.00m,
            [new("cash", 100.00m, null)],
            "اختبار طابعة Medix",
            "شكرًا لزيارتكم",
            null,
            1);

    private static void DrawReceipt(Graphics g, ReceiptPayload r, float width)
    {
        float y = 4f;
        float x = 4f;

        using var titleFont = new Font("Tahoma", 11f, FontStyle.Bold);
        using var boldFont = new Font("Tahoma", 8.5f, FontStyle.Bold);
        using var normalFont = new Font("Tahoma", 8f, FontStyle.Regular);
        using var smallFont = new Font("Tahoma", 7f, FontStyle.Regular);
        using var pen = new Pen(Color.Black, 1f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };

        using var centerRtl = new StringFormat
        {
            Alignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.DirectionRightToLeft,
        };
        using var rightRtl = new StringFormat
        {
            Alignment = StringAlignment.Near,
            FormatFlags = StringFormatFlags.DirectionRightToLeft,
        };
        using var leftLtr = new StringFormat
        {
            Alignment = StringAlignment.Far,
            FormatFlags = StringFormatFlags.DirectionRightToLeft,
        };

        void DrawCenter(string text, Font font)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            var rect = new RectangleF(x, y, width, 100f);
            var size = g.MeasureString(text, font, (int)width, centerRtl);
            g.DrawString(text, font, Brushes.Black, rect, centerRtl);
            y += size.Height + 2f;
        }

        void DrawPair(string label, string value, Font font)
        {
            float lineH = font.GetHeight(g) + 2f;
            g.DrawString(label, font, Brushes.Black, new RectangleF(x, y, width, lineH), rightRtl);
            g.DrawString(value, font, Brushes.Black, new RectangleF(x, y, width, lineH), leftLtr);
            y += lineH;
        }

        void DrawDivider()
        {
            y += 3f;
            g.DrawLine(pen, x, y, x + width, y);
            y += 5f;
        }

        DrawCenter(r.PharmacyNameAr, titleFont);
        DrawCenter(r.BranchName, normalFont);
        if (!string.IsNullOrWhiteSpace(r.BranchAddress)) DrawCenter(r.BranchAddress, smallFont);
        if (!string.IsNullOrWhiteSpace(r.BranchPhone)) DrawCenter(r.BranchPhone, smallFont);
        if (!string.IsNullOrWhiteSpace(r.ReceiptHeader)) DrawCenter(r.ReceiptHeader, smallFont);

        DrawDivider();
        DrawPair("فاتورة:", r.Number, normalFont);
        DrawPair("التاريخ:", TimeZoneInfo.ConvertTime(r.IssuedAt, CairoZone).ToString("yyyy-MM-dd HH:mm"), normalFont);
        if (!string.IsNullOrWhiteSpace(r.CashierName)) DrawPair("الكاشير:", r.CashierName, normalFont);
        if (!string.IsNullOrWhiteSpace(r.CustomerName)) DrawPair("العميل:", r.CustomerName, normalFont);

        DrawDivider();
        foreach (var line in r.Lines)
        {
            var nameRect = new RectangleF(x, y, width, 60f);
            var nameSize = g.MeasureString(line.ProductNameAr, boldFont, (int)width, rightRtl);
            g.DrawString(line.ProductNameAr, boldFont, Brushes.Black, nameRect, rightRtl);
            y += nameSize.Height;

            string detail = $"{line.Qty:0.###} {line.UnitName} × {line.UnitPrice:0.00}";
            DrawPair(detail, line.LineTotal.ToString("0.00"), smallFont);
        }

        DrawDivider();
        DrawPair("المجموع:", r.Subtotal.ToString("0.00"), normalFont);
        if (r.DiscountTotal > 0m) DrawPair("الخصم:", $"-{r.DiscountTotal:0.00}", normalFont);
        if (r.LoyaltyDiscount > 0m) DrawPair($"منه استبدال {r.LoyaltyPointsRedeemed} نقطة", $"-{r.LoyaltyDiscount:0.00}", smallFont);
        if (r.TaxTotal > 0m) DrawPair("الضريبة:", r.TaxTotal.ToString("0.00"), normalFont);
        if (r.Rounding != 0m) DrawPair("التقريب:", r.Rounding.ToString("0.00"), normalFont);
        DrawPair("الإجمالي:", r.Total.ToString("0.00"), titleFont);

        foreach (var p in r.Payments)
        {
            string label = p.Method switch
            {
                "cash" => "كاش:",
                "card" => "فيزا:",
                "wallet" => "محفظة:",
                "credit" => "آجل:",
                "cod" => "عند التسليم:",
                _ => p.Method,
            };
            DrawPair(label, p.Amount.ToString("0.00"), normalFont);
        }

        if (r.ChangeDue > 0m) DrawPair("الباقي:", r.ChangeDue.ToString("0.00"), boldFont);

        if (r.Delivery is { } delivery)
        {
            DrawDivider();
            DrawPair("توصيل:", delivery.Phone, boldFont);
            DrawCenter($"{delivery.ContactName} {delivery.Address}".Trim(), normalFont);
            if (!string.IsNullOrWhiteSpace(delivery.Notes)) DrawCenter(delivery.Notes, smallFont);
            if (delivery.Fee > 0m) DrawPair("رسوم التوصيل:", delivery.Fee.ToString("0.00"), normalFont);
            if (delivery.AmountToCollect > 0m) DrawPair("المطلوب من العميل:", delivery.AmountToCollect.ToString("0.00"), boldFont);
        }

        if (r.LoyaltyPointsEarned > 0 || r.LoyaltyBalance > 0)
        {
            DrawDivider();
            string earned = r.LoyaltyPointsEarned > 0 ? $"كسبت {r.LoyaltyPointsEarned} نقطة. " : "";
            DrawCenter(earned + (r.LoyaltyBalance is { } balance ? $"رصيدك {balance} نقطة" : ""), smallFont);
        }

        DrawDivider();
        if (!string.IsNullOrWhiteSpace(r.ReceiptFooter)) DrawCenter(r.ReceiptFooter, smallFont);
        DrawCenter("شكرًا لزيارتكم", smallFont);
        DrawBarcode();
        DrawCenter("Powered by Medix", smallFont);

        // The invoice number as a barcode: scanning it on the return screen opens the invoice.
        void DrawBarcode()
        {
            if (Code128SvgGenerator.Widths(r.Number) is not { } widths)
            {
                return;
            }

            // Whole printer dots per module, otherwise thermal heads blur narrow bars and scanners fail.
            const int quietModules = 10;
            int modules = widths.Sum() + (2 * quietModules);
            int dots = Math.Max(1, (int)(width / 100f * g.DpiX / modules));
            float dot = 100f / g.DpiX;
            float left = MathF.Round((x + ((width - (modules * dots * dot)) / 2f)) / dot) + (quietModules * dots);
            y = MathF.Ceiling((y + 4f) / dot) * dot;
            for (int i = 0; i < widths.Count; i++)
            {
                int w = widths[i] * dots;
                if (i % 2 == 0)
                {
                    g.FillRectangle(Brushes.Black, left * dot, y, w * dot, 38f);
                }

                left += w;
            }

            y += 41f;
        }
    }
}
