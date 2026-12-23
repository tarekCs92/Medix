// Shared by the purchasing screens: product search box, supplier price comparison, unit selects.
window.MedixPurchasing = (function () {
    var M = window.Medix;
    var rtl = document.documentElement.dir === 'rtl';
    function t(ar, en) { return rtl ? ar : en; }
    function nameOf(p) { return (rtl ? p.nameAr : p.nameEn) || p.nameAr || p.nameEn; }
    function num(v) { return parseFloat(M.digits(v)) || 0; }
    function round4(v) { return Math.round(M.clean(v * 10000)) / 10000; }

    // A text box with a result list under it. Enter picks an exact code/barcode match or the only result.
    function productSearch($input, $list, url, onPick) {
        var timer = null, seq = 0;
        function close() { seq++; $list.hide().empty(); }
        function pick(p) { clearTimeout(timer); close(); $input.val(''); onPick(p); }
        function run(auto) {
            clearTimeout(timer);
            var q = M.digits($input.val()).trim(), mine = ++seq;
            if (!q) { close(); return; }
            $.getJSON(url, { q: q }).done(function (items) {
                if (mine !== seq) return;
                items = items || [];
                var exact = items.filter(function (p) { return p.isExactMatch; });
                if (auto && exact.length === 1) { pick(exact[0]); return; }
                if (auto && items.length === 1) { pick(items[0]); return; }
                $list.empty();
                if (!items.length) $('<div class="list-group-item text-secondary small">').text(t('مفيش نتايج', 'No results')).appendTo($list);
                items.forEach(function (p) {
                    $('<button type="button" class="list-group-item list-group-item-action py-2 d-flex justify-content-between gap-2">')
                        .append($('<span>').text(nameOf(p) + ' ').append($('<small class="text-secondary">').text(p.code)))
                        .append(p.officialPrice != null ? $('<small class="text-primary">').text(M.money(p.officialPrice)) : '')
                        .on('click', function () { pick(p); }).appendTo($list);
                });
                $list.show();
            });
        }
        $input.on('input', function () { clearTimeout(timer); timer = setTimeout(function () { run(false); }, 200); })
            .on('keydown', function (e) {
                if (e.key === 'Enter') { e.preventDefault(); run(true); }
                if (e.key === 'Escape') close();
                if (e.key === 'ArrowDown') { e.preventDefault(); $list.find('button').first().trigger('focus'); }
            });
        $list.on('keydown', 'button', function (e) {
            if (e.key === 'ArrowDown') { e.preventDefault(); $(this).next('button').trigger('focus'); }
            if (e.key === 'ArrowUp') { e.preventDefault(); var $p = $(this).prev('button'); ($p.length ? $p : $input).trigger('focus'); }
            if (e.key === 'Escape') { close(); $input.trigger('focus'); }
        });
        $(document).on('click', function (e) { if (!$(e.target).closest($list.add($input)).length) close(); });
    }

    function unitSelect(units, unitId) {
        var $s = $('<select class="form-select form-select-sm">').attr('aria-label', t('الوحدة', 'Unit'));
        units.forEach(function (u) { $s.append($('<option>').val(u.id).text(u.name)); });
        return $s.val(unitId);
    }
    function factorOf(units, unitId) {
        var u = units.find(function (x) { return x.id === unitId; });
        return u ? u.factor : 1;
    }

    var cache = {};
    // { lastSellPrice, suppliers: [{ supplierId, supplierName, unitCost, discountPct, netCost, ... }] }, prices per price unit
    function prices(url, productId) {
        return cache[productId] || (cache[productId] = $.getJSON(url, { productId: productId }).fail(function () { delete cache[productId]; }));
    }

    function comparePrices(url, productId, title) {
        prices(url, productId).done(function (data) {
            var $m = $('<div class="modal fade" tabindex="-1"><div class="modal-dialog modal-lg modal-dialog-scrollable"><div class="modal-content">' +
                '<div class="modal-header py-2"><h5 class="modal-title fs-6"></h5><button type="button" class="btn-close" data-bs-dismiss="modal"></button></div>' +
                '<div class="modal-body p-0 table-responsive"></div></div></div></div>');
            $m.find('.btn-close').attr('aria-label', t('إغلاق', 'Close'));
            $m.find('.modal-title').text(t('آخر سعر من كل موزع: ', 'Last price per supplier: ') + title);
            var $body = $m.find('.modal-body');
            if (!data.suppliers.length) {
                $body.append($('<p class="text-secondary text-center my-4">').text(t('الصنف ده ملوش فواتير شرا قبل كده.', 'No purchases of this item yet.')));
            } else {
                var $tb = $('<tbody>');
                data.suppliers.forEach(function (s, i) {
                    $('<tr>').toggleClass('table-success', i === 0)
                        .append($('<td class="fw-semibold">').text(s.supplierName))
                        .append($('<td>').text(M.money(s.unitCost)))
                        .append($('<td>').text(s.discountPct + '%'))
                        .append($('<td>').text(s.bonusQty > 0 ? s.qty + ' + ' + s.bonusQty + ' ' + s.unitName : '-'))
                        .append($('<td class="fw-bold">').text(M.money(s.netCost)))
                        .append($('<td>').append($('<bdi>').text(s.invoiceDate)))
                        .append($('<td>').append($('<bdi>').text(s.invoiceNumber))).appendTo($tb);
                });
                var heads = [t('الموزع', 'Supplier'), t('السعر', 'Price'), t('الخصم', 'Discount'), t('البونص', 'Bonus'), t('الصافي بعد الخصم والبونص', 'Net after discount and bonus'), t('التاريخ', 'Date'), t('الفاتورة', 'Invoice')];
                $body.append($('<table class="table table-sm align-middle mb-0">')
                    .append($('<thead>').append($('<tr>').append(heads.map(function (h) { return $('<th>').text(h); })))).append($tb));
            }
            $m.appendTo('body').on('hidden.bs.modal', function () { $m.remove(); });
            new bootstrap.Modal($m[0]).show();
        });
    }

    function compareButton(url, productId, title) {
        return $('<button type="button" class="btn btn-link btn-sm p-0">').text(t('أسعار الموزعين', 'Supplier prices'))
            .on('click', function () { comparePrices(url, productId, title); });
    }
    function removeButton(run) {
        return $('<button type="button" class="btn btn-sm btn-outline-danger"><i class="bi bi-x"></i></button>')
            .attr('aria-label', t('حذف السطر', 'Remove line')).on('click', run);
    }

    return { t: t, nameOf: nameOf, num: num, round4: round4, productSearch: productSearch, unitSelect: unitSelect, factorOf: factorOf,
        prices: prices, compareButton: compareButton, removeButton: removeButton };
})();
