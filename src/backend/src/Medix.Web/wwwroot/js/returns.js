// Sales return screen: find the invoice, tap what came back, hand over the money.
$(function () {
    var cfg = JSON.parse(document.getElementById('ret-config').textContent);
    var M = window.Medix;
    var invoice = null;      // returnable invoice, or null in no-invoice mode
    var lines = [];          // rows on screen
    var method = 'cash';
    var requestId = M.newId();
    var submitting = false;

    function t(ar, en) { return cfg.isRtl ? ar : en; }
    function nameOf(p) { return cfg.isRtl ? p.productNameAr || p.nameAr : p.productNameEn || p.nameEn || p.nameAr; }
    function showError(msg) { $('#ret-error').toggleClass('d-none', !msg).text(msg || ''); }
    function showStep(step) {
        $('#ret-find').toggleClass('d-none', step !== 'find');
        $('#ret-work').toggleClass('d-none', step !== 'work');
        $('#ret-done').toggleClass('d-none', step !== 'done');
        showError('');
    }

    // ---------- 1. find the invoice ----------
    var timer = null, seq = 0;
    function find(q, openSingle) {
        clearTimeout(timer);
        var mine = ++seq;
        $.getJSON(cfg.findUrl, { q: q }).done(function (list) {
            if (mine !== seq) return;
            if (openSingle && list.length === 1) { openInvoice(list[0].id); return; }
            $('#ret-list-title').text(q ? t('نتايج البحث', 'Results') : t('آخر الفواتير', 'Recent invoices'));
            var $list = $('#ret-invoices').empty();
            list.forEach(function (i) {
                var full = i.returnedTotal > 0 && i.returnedTotal >= i.total;
                $('<button type="button" class="list-group-item list-group-item-action d-flex justify-content-between gap-3">').append(
                    $('<div class="min-w-0">').append(
                        $('<div>').append($('<bdi class="fw-semibold">').text(i.number), $('<span class="text-secondary small ms-2">').text(i.at + (i.customerName ? ' · ' + i.customerName : ''))),
                        $('<div class="small text-secondary text-truncate">').text((i.itemNames || []).join('، ') + ((i.itemNames || []).length === 3 && i.lineCount > 3 ? ' …' : ''))),
                    $('<div class="text-end text-nowrap">').append(
                        $('<div class="fw-bold">').text(M.money(i.total)),
                        i.returnedTotal > 0 ? $('<div class="small text-danger">').text(full ? t('اترجعت كلها', 'Fully returned') : t('اترجع ', 'Returned ') + M.money(i.returnedTotal)) : null)
                ).on('click', function () { openInvoice(i.id); }).appendTo($list);
            });
            $('#ret-empty').toggleClass('d-none', list.length > 0);
        }).fail(function () { showError(t('تعذر البحث، جرّب تاني', 'Search failed, try again')); });
    }
    $('#ret-search').on('input', function () {
        clearTimeout(timer);
        var q = M.digits($(this).val()).trim();
        timer = setTimeout(function () { find(q, false); }, 220);
    }).on('keydown', function (e) {
        if (e.key === 'Enter') { e.preventDefault(); find(M.digits($(this).val()).trim(), true); }
    });

    function openInvoice(id) {
        $.getJSON(cfg.returnableUrl, { id: id }).done(function (inv) {
            invoice = inv;
            lines = inv.lines.map(function (l) {
                var units = l.units.length ? l.units : [{ id: l.unitId, name: l.unitName, factor: l.unitFactor }];
                // Start with the sold unit, or a smaller one when less than a whole one is left.
                var unit = units.find(function (u) { return u.id === l.unitId && u.factor <= l.remainingQtyBase; })
                    || units.find(function (u) { return u.factor <= l.remainingQtyBase; }) || units[units.length - 1];
                return $.extend({}, l, { units: units, unit: unit, qty: 0, restock: true });
            });
            setMethod(inv.suggestedRefundMethod);
            start();
        }).fail(function (xhr) { showError(M.errorOf(xhr, t('تعذر فتح الفاتورة', 'Could not open the invoice'))); });
    }
    function start() {
        requestId = M.newId();
        $('#ret-reason').val('');
        showStep('work');
        $('#ret-free').toggleClass('d-none', !!invoice);
        $('#ret-all').toggleClass('d-none', !invoice);
        $('#ret-title').text(invoice ? t('فاتورة ', 'Invoice ') + invoice.number : t('مرتجع بدون فاتورة', 'Return without an invoice'));
        $('#ret-sub').text(invoice
            ? [M.money(invoice.total), invoice.customerName, invoice.refundedTotal > 0 ? t('اترجع قبل كده ', 'Returned before ') + M.money(invoice.refundedTotal) : null].filter(Boolean).join(' · ')
            : t('ابحث عن الصنف وحدد الكمية والسعر', 'Find the item, set quantity and price'));
        render();
        if (!invoice) $('#ret-product').trigger('focus');
    }
    $('#ret-back').on('click', function () { showStep('find'); $('#ret-search').trigger('focus').trigger('select'); });

    // ---------- 2. what came back ----------
    /** Same rule as ReturnCalculator.RefundFor: the parts of a line always add up to what was paid for it. */
    function refundOf(l) {
        var qtyBase = Math.round(l.qty * l.unit.factor);
        if (!invoice) return M.round2(l.price * l.qty);
        function upTo(q) { return M.round2(M.clean(l.paidAmount * Math.min(q, l.originalQtyBase) / l.originalQtyBase)); }
        return M.round2(upTo(l.returnedQtyBase + qtyBase) - upTo(l.returnedQtyBase));
    }
    function total() { return M.round2(lines.reduce(function (s, l) { return s + (l.qty > 0 ? refundOf(l) : 0); }, 0)); }
    function maxQty(l) { return invoice ? Math.floor(l.remainingQtyBase / l.unit.factor) : 100000; }
    function setAll(l) {
        // Largest unit that expresses everything left as a whole number.
        l.unit = l.units.find(function (u) { return l.remainingQtyBase % u.factor === 0; }) || l.units[l.units.length - 1];
        l.qty = maxQty(l);
    }

    function row(l, i) {
        var done = invoice && l.remainingQtyBase <= 0;
        var soldUnits = l.units.map(function (u) { return { name: u.name, factor: u.factor }; });
        var meta = [];
        if (invoice) {
            meta.push(t('المباع ', 'Sold ') + M.packs(l.originalQtyBase, soldUnits));
            if (l.returnedQtyBase > 0) meta.push(done ? t('اترجع كله', 'all returned') : t('فاضل ', 'left ') + M.packs(l.remainingQtyBase, soldUnits));
        }
        if (invoice && l.isReturnable === false) meta.push(t('صنف مبيرجعش', 'non-returnable item'));
        if (l.expiryDate) meta.push(t('صلاحية ', 'exp ') + l.expiryDate.slice(0, 7));
        var $info = $('<div class="min-w-0">').append(
            $('<div class="fw-semibold">').text(nameOf(l)),
            $('<div class="small text-secondary">').text(meta.join(' · ')));

        if (!invoice && l.batches.length) {
            var $batch = $('<select class="pos-batch-select mt-1">').attr('aria-label', t('التشغيلة', 'Batch'))
                .append($('<option value="">').text(t('أي تشغيلة', 'Any batch')));
            l.batches.forEach(function (b) { $batch.append($('<option>').val(b.batchId).text((b.expiryDate || '').slice(0, 7) + ' · ' + b.batchNo + ' · ' + M.money(b.sellPrice))); });
            $batch.val(l.batchId || '').on('change', function () { l.batchId = $(this).val() || null; }).appendTo($info);
        }
        if (l.qty > 0) {
            var id = 'restock-' + i;
            $('<div class="form-check small mt-1 mb-0">').append(
                $('<input type="checkbox" class="form-check-input">').attr('id', id).prop('checked', l.restock).on('change', function () { l.restock = this.checked; }),
                $('<label class="form-check-label">').attr('for', id).text(t('سليم، يرجع للمخزون', 'Good, back to stock'))).appendTo($info);
        }

        var $qty = $('<div class="ret-qty">');
        if (!done) {
            var $input = $('<input type="number" min="0" step="any" class="form-control form-control-sm">').attr({ max: maxQty(l), 'aria-label': t('الكمية', 'Qty') }).val(l.qty)
                .on('focus', function () { this.select(); })
                .on('change', function () {
                    var v = Math.max(0, parseFloat(M.digits($(this).val())) || 0);
                    // Whole number of the smallest unit, and never above what is left.
                    var base = Math.round(v * l.unit.factor);
                    if (invoice) base = Math.min(base, l.remainingQtyBase);
                    l.qty = M.clean(base / l.unit.factor);
                    render();
                });
            var $unit = $('<select class="form-select form-select-sm">').attr('aria-label', t('الوحدة', 'Unit'));
            l.units.forEach(function (u) { $unit.append($('<option>').val(u.id).text(u.name).prop('disabled', !!invoice && u.factor > l.remainingQtyBase)); });
            $unit.val(l.unit.id).on('change', function () {
                var v = $(this).val(), old = l.unit;
                l.unit = l.units.find(function (u) { return u.id === v; });
                l.qty = Math.min(l.qty, maxQty(l));
                if (!invoice) l.price = M.round2(l.price * l.unit.factor / old.factor);
                render();
            });
            $qty.append(
                $('<button type="button" class="btn btn-sm btn-outline-secondary">').text('-').attr('aria-label', t('أقل', 'Less')).on('click', function () { l.qty = Math.max(0, M.clean(l.qty - 1)); render(); }),
                $input,
                $('<button type="button" class="btn btn-sm btn-outline-secondary">').text('+').attr('aria-label', t('أكتر', 'More')).on('click', function () { l.qty = Math.min(maxQty(l), M.clean(l.qty + 1)); render(); }),
                $unit);
            if (invoice) {
                $qty.append($('<button type="button" class="btn btn-sm btn-outline-danger">').text(t('الكل', 'All')).on('click', function () { setAll(l); render(); }));
            } else {
                $qty.append(
                    $('<input type="number" min="0" step="0.01" class="form-control form-control-sm">').css('width', '88px').attr('aria-label', t('السعر', 'Price')).val(M.money(l.price))
                        .on('change', function () { l.price = Math.max(0, parseFloat(M.digits($(this).val())) || 0); render(); }),
                    $('<button type="button" class="btn btn-sm btn-link text-danger">').attr('aria-label', t('حذف', 'Remove')).append('<i class="bi bi-x-lg"></i>')
                        .on('click', function () { lines.splice(i, 1); render(); }));
            }
        }
        return $('<div class="ret-row">').toggleClass('is-picked', l.qty > 0).toggleClass('is-done', !!done)
            .append($info, $qty, $('<div class="ret-amount">').text(l.qty > 0 ? M.money(refundOf(l)) : ''));
    }

    function render() {
        var $body = $('#ret-lines').empty();
        lines.forEach(function (l, i) { $body.append(row(l, i)); });
        var sum = total(), picked = lines.some(function (l) { return l.qty > 0; });
        $('#ret-total').text(M.money(sum));
        var hasCustomer = !!(invoice && invoice.customerId);
        // Money still with the courier: nothing to hand back, the return only lowers what they collect.
        var unpaid = invoice ? invoice.unpaidDelivery : 0;
        $('[data-method="cod"]').toggleClass('d-none', !(unpaid > 0));
        $('[data-method="cash"], [data-method="card"]').toggleClass('d-none', unpaid > 0);
        $('[data-method="credit"]').toggleClass('d-none', !hasCustomer || unpaid > 0);
        renderPolicy();
        var overCash = !!invoice && (method === 'cod' ? sum > unpaid : method !== 'credit' && sum > invoice.maxCashRefund);
        var hint = '';
        if (method === 'cod') {
            hint = t('المندوب هيحصّل ', 'The courier will collect ') + M.money(unpaid - sum) + t(' بدل ', ' instead of ') + M.money(unpaid);
        } else if (invoice && invoice.maxCashRefund < invoice.total - invoice.refundedTotal) {
            hint = t('الفاتورة عليها آجل. أقصى مبلغ يترد نقدي: ', 'Part of this invoice is unpaid credit. Most that can be paid out: ') + M.money(invoice.maxCashRefund);
        }
        if (method === 'credit' && invoice) {
            hint = t('حساب ', 'Balance of ') + invoice.customerName + ': ' + M.money(invoice.customerBalance) + ' ← ' + M.money(invoice.customerBalance - sum);
        }
        $('#ret-hint').text(hint).toggleClass('text-danger', overCash).toggleClass('text-secondary', !overCash);
        $('#ret-save').prop('disabled', !picked || overCash || !cfg.hasOpenShift);
    }

    /** Tells the cashier early that a manager is needed; the server decides when saving. */
    function renderPolicy() {
        var reasons = [];
        if (invoice && !(invoice.unpaidDelivery > 0)) {
            if (invoice.isLate) reasons.push(t('عدّى ' + invoice.daysSinceSale + ' يوم على البيع والمسموح ' + invoice.returnDays, invoice.daysSinceSale + ' days since the sale, ' + invoice.returnDays + ' allowed'));
            lines.forEach(function (l) { if (l.qty > 0 && l.isReturnable === false) reasons.push(nameOf(l) + t(' مبيرجعش', ' cannot be returned')); });
        }
        var text = reasons.join('، ');
        if (text && !cfg.makesExceptions) text += cfg.approvers.length ? t('. محتاج موافقة المدير', '. A manager must approve') : t('. مش مسموح', '. Not allowed');
        $('#ret-policy').toggleClass('d-none', !text).text(text);
    }

    $('#ret-all').on('click', function () { lines.forEach(function (l) { if (l.remainingQtyBase > 0) setAll(l); }); render(); });
    function setMethod(m) {
        method = m;
        $('[data-method]').each(function () { $(this).toggleClass('active', $(this).data('method') === m); });
    }
    $('[data-method]').on('click', function () { setMethod($(this).data('method')); render(); });
    $('.ret-reasons button').on('click', function () {
        $('#ret-reason').val($(this).text());
        if ($(this).data('damaged')) { lines.forEach(function (l) { l.restock = false; }); render(); }
    });

    // ---------- without an invoice ----------
    $('#ret-no-invoice').on('click', function () { invoice = null; lines = []; setMethod('cash'); start(); });
    var productTimer = null, productSeq = 0;
    function addProduct(p) {
        var unit = p.units.find(function (u) { return u.unitId === (p.matchedUnitId || p.defaultUnitId); }) || p.units[0];
        lines.push({
            productId: p.productId, nameAr: p.nameAr, nameEn: p.nameEn, batches: p.recentBatches || [], batchId: null,
            units: p.units.map(function (u) { return { id: u.unitId, name: u.name, factor: u.factor }; }),
            unit: { id: unit.unitId, name: unit.name, factor: unit.factor }, qty: 1, price: unit.sellPrice, restock: true
        });
        $('#ret-product').val('').trigger('focus');
        $('#ret-products').empty().addClass('d-none');
        render();
    }
    function searchProduct(q, pick) {
        var mine = ++productSeq;
        if (!q) { $('#ret-products').empty().addClass('d-none'); return; }
        $.getJSON(cfg.searchUrl, { q: q }).done(function (items) {
            if (mine !== productSeq) return;
            if (pick && items.length && (items.length === 1 || items[0].isExactMatch)) { addProduct(items[0]); return; }
            var $res = $('#ret-products').empty();
            items.forEach(function (p) {
                $('<button type="button" class="list-group-item list-group-item-action py-2">').text(nameOf(p) + ' · ' + p.code)
                    .on('click', function () { addProduct(p); }).appendTo($res);
            });
            $res.toggleClass('d-none', !items.length);
        });
    }
    $('#ret-product').on('input', function () {
        clearTimeout(productTimer);
        var q = M.digits($(this).val()).trim();
        productTimer = setTimeout(function () { searchProduct(q, false); }, 180);
    }).on('keydown', function (e) {
        if (e.key === 'Enter') { e.preventDefault(); clearTimeout(productTimer); searchProduct(M.digits($(this).val()).trim(), true); }
    });

    // ---------- 3. save ----------
    function save(approval) {
        if ($('.modal.show').length || submitting || $('#ret-save').prop('disabled') || $('#ret-work').hasClass('d-none')) return;
        submitting = true;
        $('#ret-save').prop('disabled', true);
        showError('');
        M.postJson(cfg.createUrl, {
            branchId: null,
            originalInvoiceId: invoice ? invoice.invoiceId : null,
            customerId: invoice ? invoice.customerId : null,
            refundMethod: method,
            reason: $('#ret-reason').val().trim() || null,
            clientRequestId: requestId,
            approval: approval || null,
            lines: lines.filter(function (l) { return l.qty > 0; }).map(function (l) {
                return {
                    originalLineId: invoice ? l.originalLineId : null,
                    productId: l.productId, unitId: l.unit.id, qty: l.qty,
                    qtyBase: Math.round(l.qty * l.unit.factor),
                    unitPrice: invoice ? null : l.price,
                    batchId: invoice ? null : l.batchId, restock: l.restock
                };
            })
        }).done(function (res) {
            $('#ret-done-number').text(res.number);
            $('#ret-done-total').text(M.money(res.total));
            $('#ret-done-label').text(method === 'credit' ? t('اتخصم من حساب العميل', 'Taken off the customer account')
                : method === 'cod' ? t('اتخصم من المطلوب مع المندوب', 'Taken off what the courier collects')
                : method === 'card' ? t('رجّع على الكارت', 'Refund to the card') : t('سلّم العميل', 'Hand to the customer'));
            $('#ret-done-exchange').toggleClass('d-none', method !== 'cash' || !cfg.canSell).off('click').on('click', function () {
                try { sessionStorage.setItem('medix.pos.exchange', JSON.stringify({ number: res.number, amount: res.total })); } catch (e) { }
                window.location.href = cfg.posUrl;
            });
            $('#ret-done-print').off('click').on('click', function () {
                $('#receipt-frame').remove();
                $('<iframe id="receipt-frame" class="pos-receipt-frame" aria-hidden="true" tabindex="-1">').attr('src', cfg.receiptUrl + '/' + res.id + '?embed=true').appendTo('body');
            });
            $('#ret-done-details').attr('href', res.redirectUrl);
            showStep('done');
            $('#ret-done-new').trigger('focus');
        }).fail(function (xhr) {
            if (M.needsApproval(xhr) && cfg.approvers.length) {
                M.askApproval(cfg.approvers, M.errorOf(xhr, '')).done(save);
                return;
            }
            showError(xhr.status === 0 ? t('السيرفر مش بيرد. دوس حفظ تاني ومش هيتكرر', 'Server not responding. Save again; it will not post twice')
                : M.errorOf(xhr, t('تعذر حفظ المرتجع', 'Could not save the return')));
        }).always(function () { submitting = false; render(); });
    }
    $('#ret-save').on('click', function () { save(); });
    $('#ret-done-new').on('click', function () { showStep('find'); $('#ret-search').val('').trigger('focus'); find('', false); });

    $(document).on('keydown', function (e) {
        if (e.key === 'F2') { e.preventDefault(); if ($('#ret-done').hasClass('d-none') && invoice === null && !$('#ret-work').hasClass('d-none')) $('#ret-product').trigger('focus'); else { showStep('find'); $('#ret-search').trigger('focus').trigger('select'); } }
        else if (e.key === 'F9' && cfg.canSell) { e.preventDefault(); window.location.href = cfg.posUrl; }
        else if (e.key === 'F10') {
            e.preventDefault();
            if (document.activeElement) document.activeElement.blur();
            if (!e.originalEvent.repeat) save();
        }
    });

    if (cfg.invoiceId) openInvoice(cfg.invoiceId);
    else { $('#ret-search').val(cfg.query || '').trigger('focus'); find(cfg.query || '', !!cfg.query); }
});
