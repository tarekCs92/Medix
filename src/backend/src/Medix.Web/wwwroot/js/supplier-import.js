// Supplier invoice import: file -> columns -> matched lines -> draft invoice.
$(function () {
    var P = window.MedixPurchasing, M = window.Medix, t = P.t, num = P.num;
    var cfg = JSON.parse(document.getElementById('import-config').textContent);
    var file = null, lines = [], PREVIEW_ROWS = 6;

    function fail(text) { $('#imp-error').removeClass('d-none').text(text); window.scrollTo({ top: 0, behavior: 'smooth' }); }
    function busy($btn, request) {
        $('#imp-error').addClass('d-none');
        $btn.prop('disabled', true);
        return request.always(function () { $btn.prop('disabled', false); })
            .fail(function (xhr) { fail(M.errorOf(xhr, t('حصل خطأ. جرّب تاني.', 'Something went wrong. Try again.'))); });
    }

    $('#imp-supplier').on('change', function () {
        $('#imp-columns, #imp-review').addClass('d-none');
        var id = $(this).val(), $o = $('#imp-order');
        $o.children().slice(1).remove();
        if (id) $.getJSON(cfg.ordersUrl, { supplierId: id }).done(function (orders) {
            orders.forEach(function (o) { $o.append($('<option>').val(o.id).text(o.number + ' · ' + o.orderDate)); });
        });
    });

    $('#imp-read').on('click', function () {
        var f = $('#imp-file')[0].files[0], supplierId = $('#imp-supplier').val();
        if (!supplierId || !f) { fail(t('اختار الموزع والملف الأول', 'Choose the supplier and the file first')); return; }
        var data = new FormData();
        data.append('supplierId', supplierId); data.append('file', f);
        busy($(this), $.ajax({ url: cfg.readUrl, method: 'POST', data: data, processData: false, contentType: false })).done(function (r) {
            file = r;
            $('#imp-saved').toggleClass('d-none', !r.fromSavedMapping);
            $('#imp-header').val(r.headerRow + 1).attr('max', r.rows.length);
            $('#imp-columns').removeClass('d-none');
            $('#imp-review').addClass('d-none');
            renderGrid();
        });
    });

    $('#imp-header').on('change', function () {
        if (!file) return;
        file.headerRow = Math.min(file.rows.length - 1, Math.max(0, num($(this).val()) - 1));
        renderGrid();
    });

    function renderGrid() {
        var rows = file.rows.slice(file.headerRow, file.headerRow + PREVIEW_ROWS);
        var width = Math.max.apply(null, rows.map(function (r) { return r.length; }));
        var $head = $('<tr>');
        for (var c = 0; c < width; c++) (function (col) {
            var $s = $('<select class="form-select form-select-sm" style="min-width: 130px;">').attr('aria-label', t('عمود ', 'Column ') + (col + 1))
                .append($('<option value="">').text(t('تجاهل', 'Ignore')));
            cfg.fields.forEach(function (f) { $s.append($('<option>').val(f.key).text(f.label)); });
            var current = Object.keys(file.mapping).find(function (k) { return file.mapping[k] === col; });
            $s.val(current || '').on('change', function () {
                Object.keys(file.mapping).forEach(function (k) { if (file.mapping[k] === col) delete file.mapping[k]; });
                if ($(this).val()) file.mapping[$(this).val()] = col;
                renderGrid();
            });
            $head.append($('<th>').toggleClass('table-success', !!current).append($s));
        })(c);
        var $body = $('<tbody>');
        rows.forEach(function (r, i) {
            var $tr = $('<tr>').toggleClass('fw-bold table-light', i === 0);
            for (var c = 0; c < width; c++) $tr.append($('<td>').text(r[c] || ''));
            $body.append($tr);
        });
        $('#imp-grid').empty().append($('<thead>').append($head), $body);
    }

    $('#imp-match').on('click', function () {
        busy($(this), M.postJson(cfg.matchUrl, { supplierId: $('#imp-supplier').val(), rows: file.rows, headerRow: file.headerRow, mapping: file.mapping })).done(function (r) {
            lines = r.lines.map(function (l) { l.confirmed = l.matchKind !== 'suggested'; return l; });
            $('#imp-review').removeClass('d-none');
            render();
            $('#imp-review')[0].scrollIntoView({ behavior: 'smooth' });
        });
    });

    // What still stops this line from being saved, or null.
    function problem(l) {
        if (!l.product) return t('اختار الصنف', 'Choose the product');
        if (!l.confirmed) return t('أكّد إن ده نفس الصنف', 'Confirm this is the same item');
        if (!(l.qty > 0) && !(l.bonusQty > 0)) return t('اكتب الكمية', 'Enter the quantity');
        return null;
    }
    // Worth a look, but the draft can hold it.
    function notes(l) {
        var out = [];
        if (l.product && l.product.trackExpiry && !l.expiryDate) out.push(l.expiryUnreadable ? t('الصلاحية مش مقروءة', 'Expiry not readable') : t('مفيش صلاحية', 'No expiry'));
        if (!(l.sellPrice > 0)) out.push(t('مفيش سعر بيع', 'No sell price'));
        if (!(l.unitCost > 0) && l.qty > 0) out.push(t('التكلفة صفر', 'Cost is zero'));
        return out;
    }
    function net(l) {
        var after = M.round2(l.qty * l.unitCost); after -= M.round2(after * l.discountPct / 100);
        return M.round2(after) + M.round2(after * l.taxRate / 100);
    }

    function summarize() {
        var open = lines.filter(problem).length, sum = lines.reduce(function (s, l) { return s + net(l); }, 0);
        $('#imp-summary').text(t(lines.length + ' صنف، ' + (open ? open + ' محتاج مراجعة' : 'كلهم جاهزين'), lines.length + ' items, ' + (open ? open + ' need attention' : 'all ready')))
            .toggleClass('text-danger fw-semibold', open > 0);
        $('#imp-total').text(M.money(sum));
    }

    function cell(l, key, refresh, type) {
        return $('<td>').append($('<input class="form-control form-control-sm" style="min-width: 74px;">').attr('type', type || 'number').attr(type ? {} : { min: 0, step: 'any' })
            .val(l[key] == null ? '' : l[key]).on('input change', function () { l[key] = type ? ($(this).val() || null) : num($(this).val()); refresh(); }));
    }

    function render() {
        var only = $('#imp-only-open').is(':checked');
        var $b = $('#imp-lines').empty();
        lines.forEach(function (l, i) {
            if (only && !problem(l) && !notes(l).length) return;
            var $r = $('<tr>'), $state = $('<div class="small">'), $net = $('<td class="fw-semibold">');
            function refresh() {
                var p = problem(l), n = notes(l);
                $r.toggleClass('table-danger', !!p).toggleClass('table-warning', !p && n.length > 0);
                $state.text(p || n.join(' · ')).toggleClass('text-danger', !!p);
                $net.text(M.money(net(l)));
                summarize();
            }
            var $product = $('<td class="position-relative">');
            if (l.product) {
                $product.append($('<div class="fw-semibold">').text(P.nameOf(l.product) + ' ').append($('<small class="text-secondary">').text(l.product.code)));
                if (!l.confirmed) $product.append($('<button type="button" class="btn btn-sm btn-success py-0 me-1">').text(t('أيوه، هو ده', 'Yes, same item')).on('click', function () { l.confirmed = true; render(); }));
                $product.append($('<button type="button" class="btn btn-sm btn-link p-0">').text(t('غيّره', 'Change')).on('click', function () { l.product = null; render(); }));
            } else {
                var $in = $('<input type="text" class="form-control form-control-sm" autocomplete="off">').attr('placeholder', t('ابحث عن الصنف', 'Search products'));
                var $list = $('<div class="list-group position-absolute shadow start-0 end-0" style="z-index: 1050; display: none;">');
                P.productSearch($in, $list, cfg.lookupUrl, function (p) {
                    l.product = p; l.unitId = p.matchedUnitId || p.priceUnitId; l.confirmed = true;
                    if (!(l.sellPrice > 0) && p.officialPrice != null) l.sellPrice = p.officialPrice;
                    render();
                });
                $product.append($in, $list);
            }
            $product.append($state);
            var $unit = $('<td>');
            if (l.product) $unit.append(P.unitSelect(l.product.units, l.unitId).on('change', function () { l.unitId = $(this).val(); }));
            $r.append(
                $('<td class="small">').append($('<div>').text(l.sourceName || ''), $('<bdi class="text-secondary">').text(l.sourceCode || '')),
                $product, $unit, cell(l, 'qty', refresh), cell(l, 'bonusQty', refresh), cell(l, 'unitCost', refresh), cell(l, 'discountPct', refresh), cell(l, 'taxRate', refresh),
                cell(l, 'batchNo', refresh, 'text'), cell(l, 'expiryDate', refresh, 'date'), cell(l, 'sellPrice', refresh), $net,
                $('<td>').append(P.removeButton(function () { lines.splice(i, 1); render(); }))).appendTo($b);
            refresh();
        });
        summarize();
    }
    $('#imp-only-open').on('change', render);

    $('#imp-create').on('click', function () {
        if (!lines.length) return;
        if (lines.some(problem)) { $('#imp-only-open').prop('checked', true); render(); fail(t('في أصناف لسه محتاجة مراجعة', 'Some items still need attention')); return; }
        busy($(this), M.postJson(cfg.createUrl, {
            supplierId: $('#imp-supplier').val(), supplierInvoiceNo: $('#imp-number').val() || null, invoiceDate: $('#imp-date').val(),
            purchaseOrderId: $('#imp-order').val() || null, header: file.rows[file.headerRow], mapping: file.mapping,
            lines: lines.map(function (l) {
                return { sourceCode: l.sourceCode, sourceName: l.sourceName, line: {
                    productId: l.product.id, unitId: l.unitId, qty: l.qty, bonusQty: l.bonusQty, unitCost: l.unitCost, discountPct: l.discountPct,
                    discountAmount: 0, taxRate: l.taxRate, batchNo: l.batchNo || '-', expiryDate: l.expiryDate, sellPrice: l.sellPrice } };
            })
        })).done(function (r) { window.location.href = r.redirectUrl; });
    });
});
