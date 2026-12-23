using Medix.Modules.Purchasing.Domain;

namespace Medix.UnitTests;

public class SupplierInvoiceParserTests
{
    [Fact]
    public void Finds_the_header_under_a_title_and_guesses_arabic_columns()
    {
        List<string?[]> rows =
        [
            ["شركة التوزيع", null, null, null, null, null, null],
            ["كود الصنف", "اسم الصنف", "الكمية", "بونص", "سعر الجمهور", "الخصم", "الصلاحية"],
            ["77", "بنادول اكسترا", "10+1", null, "55.50", "0.25", "06/2028"],
            ["78", "كونجستال", "٣", "1", "40", "0.2", "2028-07-01"],
            [null, "الإجمالي", null, null, "999", null, null],
        ];

        var (header, mapping) = SupplierInvoiceParser.Detect(rows);
        Assert.Equal(1, header);
        Assert.Equal(0, mapping[ImportFields.Code]);
        Assert.Equal(1, mapping[ImportFields.Name]);
        Assert.Equal(4, mapping[ImportFields.SellPrice]);
        Assert.Equal(6, mapping[ImportFields.Expiry]);

        var parsed = SupplierInvoiceParser.Parse(rows, header, mapping);
        Assert.Equal(2, parsed.Rows.Count);
        Assert.Single(parsed.SkippedRows);

        var first = parsed.Rows[0];
        Assert.Equal((10m, 1m), (first.Qty, first.BonusQty));
        Assert.Equal((55.50m, 25m), (first.UnitCost!.Value, first.DiscountPct));
        Assert.Equal(new DateOnly(2028, 6, 30), first.ExpiryDate);

        var second = parsed.Rows[1];
        Assert.Equal((3m, 1m), (second.Qty, second.BonusQty));
        Assert.Equal(new DateOnly(2028, 7, 31), second.ExpiryDate);
    }

    [Fact]
    public void Net_price_is_the_cost_and_is_not_discounted_again()
    {
        List<string?[]> rows = [["Item name", "Qty", "Public price", "Discount", "Net price"], ["Panadol", "2", "100", "20", "80"]];
        var (header, mapping) = SupplierInvoiceParser.Detect(rows);
        var row = Assert.Single(SupplierInvoiceParser.Parse(rows, header, mapping).Rows);
        Assert.Equal((80m, 0m, 100m), (row.UnitCost!.Value, row.DiscountPct, row.SellPrice!.Value));
    }

    [Fact]
    public void Matcher_marks_a_close_name_as_a_suggestion_only()
    {
        Guid extra = Guid.NewGuid(), plain = Guid.NewGuid();
        var matcher = new ProductNameMatcher([(extra, "بنادول إكسترا 24 قرص", "Panadol Extra 24 tab"), (plain, "كونجستال 20 قرص", "Congestal 20 tab")]);

        Assert.Equal((extra, true), matcher.Find("بنادول اكسترا 24 قرص"));
        var close = matcher.Find("بنادول اكسترا 24 قرص جديد");
        Assert.True(close is null || (close.Value.ProductId == extra && !close.Value.Exact));
        Assert.Null(matcher.Find("صنف مش عندنا خالص"));
    }

    [Fact]
    public void Receipt_covers_repeated_products_line_by_line_and_sets_the_status()
    {
        Guid product = Guid.NewGuid(), other = Guid.NewGuid();
        PurchaseOrderLine Line(Guid p, int qty) => new() { ProductId = p, QtyBase = qty, UnitFactor = 1, Qty = qty };
        var order = new PurchaseOrder { Number = "PO", Status = PurchaseOrderStatus.Sent, Lines = [Line(product, 10), Line(product, 5), Line(other, 4)] };

        order.ApplyReceipt([(product, 12)]);
        Assert.Equal(PurchaseOrderStatus.Partial, order.Status);
        Assert.Equal(3, order.Lines.Where(l => l.ProductId == product).Sum(l => l.RemainingBase));

        order.ApplyReceipt([(product, 9), (other, 4), (Guid.NewGuid(), 7)]);
        Assert.Equal(PurchaseOrderStatus.Received, order.Status);
        Assert.All(order.Lines, l => Assert.Equal(0, l.RemainingBase));
    }
}
