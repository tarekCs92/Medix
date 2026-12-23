// A customer's monthly medicines (Areas/Sales/Views/Refills/Edit.cshtml).
$(function () {
    var cfg = JSON.parse(document.getElementById('rf-config').textContent);
    var M = window.Medix, lines = [], timer = null, seq = 0;
    function t(ar, en) { return cfg.isRtl ? ar : en; }
    function nameOf(p) { return (cfg.isRtl ? p.nameAr : p.nameEn) || p.nameAr; }
    function showError(msg) { $('#rf-error').toggleClass('d-none', !msg).text(msg || ''); }

    function add(p, saved) {
        if (lines.some(function (l) { return l.product.productId === p.productId; })) return;
        saved = saved || {};
        lines.push({
            product: p, unitId: saved.unitId || p.matchedUnitId || p.defaultUnitId, qty: saved.qty || 1,
            intervalDays: saved.intervalDays || 30, nextDueOn: saved.nextDueOn || '', note: saved.note || ''
        });
    }
    function field(l, key, $el) {
        return $el.addClass($el.is('select') ? 'form-select form-select-sm' : 'form-control form-control-sm').val(l[key]).on('change', function () { l[key] = $(this).val(); });
    }
    function render() {
        var $body = $('#rf-lines').empty();
        if (!lines.length) {
            $body.append($('<tr>').append($('<td colspan="7" class="text-center text-secondary py-4">').text(t('ضيف الأصناف اللي العميل بياخدها كل شهر', 'Add what the customer takes every month'))));
        }
        lines.forEach(function (l, i) {
            var $unit = $('<select>').attr('aria-label', t('الوحدة', 'Unit'));
            l.product.units.forEach(function (u) { $unit.append($('<option>').val(u.unitId).text(u.name)); });
            $body.append($('<tr>').append(
                $('<td class="fw-semibold">').text(nameOf(l.product)),
                $('<td>').append(field(l, 'qty', $('<input type="number" min="0.001" step="any">').attr('aria-label', t('الكمية', 'Qty')))),
                $('<td>').append(field(l, 'unitId', $unit)),
                $('<td>').append(field(l, 'intervalDays', $('<input type="number" min="1" max="365" step="1">').attr('aria-label', t('كل كام يوم', 'Every (days)')))),
                $('<td>').append(field(l, 'nextDueOn', $('<input type="date">').attr({ 'aria-label': t('الميعاد الجاي', 'Next date'), title: t('سيبه فاضي ويتحسب من النهارده', 'Leave empty to count from today') }))),
                $('<td>').append(field(l, 'note', $('<input type="text" maxlength="200">').attr('aria-label', t('ملاحظة', 'Note')))),
                $('<td>').append($('<button type="button" class="btn btn-sm btn-link text-danger p-0">').attr('aria-label', t('حذف', 'Remove')).append('<i class="bi bi-x-lg"></i>')
                    .on('click', function () { lines.splice(i, 1); render(); }))));
        });
    }

    function search(pick) {
        clearTimeout(timer);
        var q = M.digits($('#rf-product').val()).trim(), mine = ++seq;
        if (!q) { $('#rf-products').addClass('d-none').empty(); return; }
        $.getJSON(cfg.searchUrl, { q: q, limit: 10 }).done(function (items) {
            if (mine !== seq) return;
            function choose(p) { add(p); $('#rf-product').val('').trigger('focus'); $('#rf-products').addClass('d-none').empty(); render(); }
            if (pick && items.length && (items.length === 1 || items[0].isExactMatch)) { choose(items[0]); return; }
            var $res = $('#rf-products').empty();
            items.forEach(function (p) { $('<button type="button" class="list-group-item list-group-item-action py-2">').text(nameOf(p) + ' · ' + p.code).on('click', function () { choose(p); }).appendTo($res); });
            $res.toggleClass('d-none', !items.length);
        });
    }
    $('#rf-product').on('input', function () { clearTimeout(timer); timer = setTimeout(function () { search(false); }, 180); })
        .on('keydown', function (e) { if (e.key === 'Enter') { e.preventDefault(); search(true); } });

    $('#rf-save').on('click', function () {
        var $btn = $(this).prop('disabled', true);
        showError('');
        M.postJson(cfg.saveUrl, {
            lines: lines.map(function (l) {
                return {
                    productId: l.product.productId, unitId: l.unitId, qty: parseFloat(M.digits(l.qty)) || 0,
                    intervalDays: parseInt(M.digits(l.intervalDays), 10) || 0, nextDueOn: l.nextDueOn || null, note: l.note || null
                };
            })
        }).done(function (r) { window.location.href = r.redirectUrl; })
            .fail(function (xhr) { showError(M.errorOf(xhr, t('تعذر الحفظ', 'Could not save'))); $btn.prop('disabled', false); });
    });

    var start = cfg.items.concat(cfg.suggested || []);
    render();
    if (start.length) {
        // Saving sends the whole list, so nothing may be saved before the current one is on screen.
        $('#rf-save').prop('disabled', true);
        M.postJson(cfg.productsUrl, start.map(function (i) { return i.productId; })).done(function (products) {
            var byId = {}, gone = 0;
            products.forEach(function (p) { byId[p.productId] = p; });
            start.forEach(function (i) { if (byId[i.productId]) add(byId[i.productId], i); else gone++; });
            render();
            if (gone) showError(t('في أصناف موقوفة مش ظاهرة، ولو حفظت هتتشال من القايمة: ', 'Inactive items are hidden and will be removed when you save: ') + gone);
            $('#rf-save').prop('disabled', false);
        }).fail(function (xhr) { showError(M.errorOf(xhr, t('تعذر فتح القايمة، حدّث الصفحة', 'Could not load the list, refresh the page'))); });
    }
});
