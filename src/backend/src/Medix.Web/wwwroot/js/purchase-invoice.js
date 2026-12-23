// Purchase invoice form. Lines live in `lines`; every change is written to the inputs the server binds.
$(function () {
    var P = window.MedixPurchasing, M = window.Medix, t = P.t, num = P.num;
    var cfg = JSON.parse(document.getElementById('invoice-config').textContent);
    var today = cfg.today;

    function hidden(name, value) { return $('<input type="hidden">').attr('data-field', name).val(value == null ? '' : value); }
    function field(name, value, attrs) {
        return $('<input type="number" class="form-control form-control-sm">').attr('data-field', name).attr($.extend({ step: 'any', min: 0 }, attrs)).val(value);
    }

    function addRow(l) {
        var unitFactor = P.factorOf(l.units, l.unitId);
        var $r = $('<tr class="line-row">').data('line', l);
        var $unit = P.unitSelect(l.units, l.unitId).attr('data-field', 'UnitId').on('change', function () {
            var next = P.factorOf(l.units, $(this).val());
            var $cost = $r.find('[data-field=UnitCost]');
            $cost.val(P.round4(num($cost.val()) * next / unitFactor));
            unitFactor = next;
            recalc();
        });
        var $discount = field('DiscountPct', l.discountAmount > 0 ? '' : l.discountPct, { max: 100 });
        if (l.discountAmount > 0) $discount.attr('placeholder', M.money(l.discountAmount));
        // An amount wins over a percentage on the server, so typing a percentage must clear it.
        $discount.on('input', function () { $r.find('[data-field=DiscountAmount]').val(0); $(this).removeAttr('placeholder'); });
        $r.append(
            $('<td>').append($('<div class="fw-semibold">').text(l.productName), P.compareButton(cfg.pricesUrl, l.productId, l.productName),
                $('<div class="small text-danger line-warning">'), hidden('ProductId', l.productId), hidden('DiscountAmount', l.discountAmount || 0)),
            $('<td>').append($unit),
            $('<td>').append(field('Qty', l.qty)),
            $('<td>').append(field('BonusQty', l.bonusQty)),
            $('<td>').append(field('UnitCost', l.unitCost)),
            $('<td>').append($discount),
            $('<td>').append(field('TaxRate', l.taxRate, { max: 100 })),
            $('<td>').append($('<input class="form-control form-control-sm" dir="ltr" maxlength="64" data-field="BatchNo">').val(l.batchNo || '-')),
            $('<td>').append($('<input type="date" class="form-control form-control-sm" data-field="ExpiryDate">').val(l.expiryDate || '')),
            $('<td>').append(field('SellPrice', l.sellPrice)),
            $('<td class="line-total fw-semibold text-end">'),
            $('<td>').append(P.removeButton(function () { $r.remove(); recalc(); $('#product-search').trigger('focus'); })));
        $('#lines-body').append($r);
        return $r;
    }

    function recalc() {
        var sub = 0, discounts = 0, rows = [];
        $('#lines-body tr.line-row').each(function (i) {
            var $r = $(this);
            $r.find('[data-field]').each(function () { this.name = 'Lines[' + i + '].' + this.getAttribute('data-field'); });
            function v(f) { return num($r.find('[data-field=' + f + ']').val()); }
            var gross = M.round2(v('Qty') * v('UnitCost'));
            var disc = v('DiscountAmount') > 0 ? Math.min(gross, v('DiscountAmount')) : M.round2(gross * v('DiscountPct') / 100);
            sub += gross; discounts += disc;
            rows.push({ $r: $r, v: v, after: gross - disc });
        });
        var base = sub - discounts, invDisc = Math.min(num($('#invoice-discount').val()), base), tax = 0, total = 0;
        rows.forEach(function (d) {
            var net = d.after - (base > 0 ? invDisc * d.after / base : 0);
            var lineTax = M.round2(net * d.v('TaxRate') / 100), lineTotal = M.round2(net) + lineTax;
            tax += lineTax; total += lineTotal;
            d.$r.find('.line-total').text(M.money(lineTotal));

            var l = d.$r.data('line'), warnings = [];
            var units = (d.v('Qty') + d.v('BonusQty')) * P.factorOf(l.units, d.$r.find('[data-field=UnitId]').val());
            var cost = units > 0 ? lineTotal / units * l.priceUnitFactor : 0, sell = d.v('SellPrice');
            var expiry = d.$r.find('[data-field=ExpiryDate]').val();
            if (sell <= 0) warnings.push(t('اكتب سعر البيع', 'Enter the sell price'));
            else if (cost > sell) warnings.push(t('التكلفة ' + M.money(cost) + ' أعلى من سعر البيع', 'Cost ' + M.money(cost) + ' is above the sell price'));
            if (l.trackExpiry && !expiry) warnings.push(t('اكتب الصلاحية', 'Enter the expiry'));
            else if (expiry && expiry < today) warnings.push(t('منتهي الصلاحية', 'Expired'));
            d.$r.find('.line-warning').text(warnings.join(' · '));
        });
        $('#sum-subtotal').text(M.money(sub));
        $('#sum-tax').text(M.money(tax));
        $('#sum-total').text(M.money(total));
        if ($('#payment-type').val() === 'cash') $('#paid-amount').val(M.money(total));
        $('#lines-empty').toggleClass('d-none', rows.length > 0);
    }

    // A new line starts from what this supplier charged last time, otherwise from the official price.
    function addProduct(p) {
        P.prices(cfg.pricesUrl, p.id).always(function (data) {
            data = data && data.suppliers ? data : { lastSellPrice: null, suppliers: [] };
            var last = data.suppliers.find(function (s) { return s.supplierId === $('#SupplierId').val(); });
            var unitId = p.matchedUnitId || p.priceUnitId;
            var sell = p.officialPrice != null ? p.officialPrice : data.lastSellPrice || 0;
            var $r = addRow({
                productId: p.id, productName: P.nameOf(p) + ' (' + p.code + ')', units: p.units, unitId: unitId, qty: 1, bonusQty: 0,
                unitCost: P.round4((last ? last.unitCost : sell) * P.factorOf(p.units, unitId) / p.priceUnitFactor),
                discountPct: last ? last.discountPct : 0, discountAmount: 0, taxRate: p.taxRate, batchNo: '-', expiryDate: '',
                sellPrice: sell, priceUnitFactor: p.priceUnitFactor, trackExpiry: p.trackExpiry
            });
            recalc();
            $r.find('[data-field=Qty]').trigger('focus').trigger('select');
        });
    }

    cfg.lines.forEach(addRow);
    recalc();
    P.productSearch($('#product-search'), $('#search-results'), cfg.lookupUrl, addProduct);
    $('#purchase-form').on('input change', 'input, select', recalc);
    $('.submit-btn').on('click', function () {
        if (!$('#purchase-form').valid()) return;
        $('#submit-action').val($(this).data('action'));
        $('.submit-btn').prop('disabled', true);
        $('#purchase-form').trigger('submit');
    });
});
