// Sell screen. Configuration and URLs come from Areas/Sales/Views/Pos/Index.cshtml (#pos-config).
$(function () {
    var cfg = JSON.parse(document.getElementById('pos-config').textContent);
    var M = window.Medix;
    var TERMINAL_KEY = 'medix.print.terminal';
    var EXCHANGE_KEY = 'medix.pos.exchange';

    var cart = [];
    var customer = null;
    var activeHeldId = null;
    var requestId = M.newId();
    var selectedIdx = -1;
    var payMode = 'cash';
    var cashEdited = false;
    var submitting = false;
    var lastSale = null;
    var exchange = null;

    function t(ar, en) { return cfg.isRtl ? ar : en; }
    function nameOf(p) { return (cfg.isRtl ? p.nameAr : p.nameEn) || p.nameAr; }
    function num(sel) { return parseFloat(M.digits($(sel).val())) || 0; }

    // ---------- messages ----------
    var alertTimer = null;
    function showAlert(msg, kind, actions) {
        var $a = $('#pos-alert').removeClass('d-none alert-success alert-danger alert-warning')
            .addClass('alert-' + (kind || 'success')).empty().append($('<span>').text(msg));
        (actions || []).forEach(function (act) {
            $('<button type="button" class="btn btn-sm btn-light border ms-2">').text(act.label)
                .on('click', function () { hideAlert(); act.run(); }).appendTo($a);
        });
        if (kind === 'danger' || kind === 'warning') beep();
        clearTimeout(alertTimer);
        alertTimer = setTimeout(hideAlert, (actions || []).length ? 12000 : (kind === 'success' ? 3500 : 7000));
    }
    function hideAlert() { $('#pos-alert').addClass('d-none').empty(); }

    // Cashiers look at the box, not the screen: a wrong scan must be heard.
    var audio = null;
    function beep() {
        try {
            audio = audio || new (window.AudioContext || window.webkitAudioContext)();
            var o = audio.createOscillator(), g = audio.createGain();
            o.frequency.value = 330; g.gain.value = 0.08;
            o.connect(g); g.connect(audio.destination);
            o.start(); o.stop(audio.currentTime + 0.18);
        } catch (e) { }
    }

    // ---------- pricing (mirrors SalesCalculator + FefoAllocator on the server) ----------
    function unitPriceFrom(batchPrice, priceFactor, unitFactor) {
        if (unitFactor === priceFactor) return M.round2(batchPrice);
        var raw = batchPrice * unitFactor / priceFactor;
        if (!cfg.priceRounding) return M.round2(raw);
        var rounded = Math.round(M.clean(raw / cfg.priceRounding)) * cfg.priceRounding;
        return M.round2(rounded <= 0 && raw > 0 ? cfg.priceRounding : rounded);
    }

    function unitOf(item) {
        return item.units.find(function (u) { return u.unitId === item.unitId; }) || item.units[0];
    }

    /** Prices one line from the batches it will really be taken from. `left` is what earlier lines left in each batch. */
    function priceLine(item, left) {
        var unit = unitOf(item);
        var exactBase = M.clean(item.qty * unit.factor);
        var need = Math.round(exactBase);
        var allocs = [];
        var order = item.batches.slice();
        if (item.batchId) {
            order.sort(function (a, b) { return (b.batchId === item.batchId) - (a.batchId === item.batchId); });
        }
        var remaining = need;
        order.forEach(function (b) {
            var available = left[b.batchId] === undefined ? b.qtyBase : left[b.batchId];
            var take = Math.min(available, remaining);
            if (take <= 0) return;
            left[b.batchId] = available - take;
            remaining -= take;
            allocs.push({ batch: b, qtyBase: take, price: b.sellPrice, factor: b.priceUnitFactor });
        });
        if (remaining > 0) {
            var last = allocs[allocs.length - 1];
            if (last) last.qtyBase += remaining;
            else allocs.push({ batch: null, qtyBase: remaining, price: item.refPrice, factor: item.refPriceFactor });
        }

        var r = { gross: 0, disc: 0, tax: 0, allocs: allocs, shortBase: remaining, needBase: need, fractional: Math.abs(exactBase - need) > 1e-6 };
        allocs.forEach(function (a) {
            a.unitPrice = item.priceOverride != null ? item.priceOverride : unitPriceFrom(a.price, a.factor, unit.factor);
            var gross = M.round2(a.qtyBase / unit.factor * a.unitPrice);
            var disc = M.round2(gross * (item.discountPct || 0) / 100);
            r.gross += gross;
            r.disc += disc;
            r.tax += M.round2(M.round2(gross - disc) * (item.taxRate || 0) / 100);
        });
        r.unitPrice = allocs[0].unitPrice;
        r.mixedPrice = allocs.some(function (a) { return a.unitPrice !== r.unitPrice; });
        r.net = M.round2(r.gross - r.disc);
        return r;
    }

    function priceCart() {
        var left = {};
        var c = { lines: [], subtotal: 0, lineDisc: 0, tax: 0, hasShort: false };
        cart.forEach(function (item) {
            var line = priceLine(item, left);
            c.lines.push(line);
            c.subtotal += line.gross;
            c.lineDisc += line.disc;
            c.tax += line.tax;
            if (line.shortBase > 0) c.hasShort = true;
        });
        c.subtotal = M.round2(c.subtotal);
        c.tax = M.round2(c.tax);
        var after = M.round2(c.subtotal - c.lineDisc);
        c.invDisc = M.round2(after * num('#pos-inv-discount') / 100);
        c.discount = M.round2(c.lineDisc + c.invDisc);
        c.points = usablePoints(after - c.invDisc);
        c.loyalty = pointsValue(c.points);
        var raw = M.round2(c.subtotal - c.discount - c.loyalty + c.tax);
        c.total = cfg.priceRounding ? M.round2(Math.round(M.clean(raw / cfg.priceRounding)) * cfg.priceRounding) : raw;
        c.rounding = M.round2(c.total - raw);
        return c;
    }

    // ---------- loyalty points ----------
    function pointsValue(points) { return M.round2(M.clean(points * cfg.pointValue)); }
    /** What was typed, cut down to the balance and to the value of the goods; 0 when that is below the branch minimum. */
    function usablePoints(net) {
        if (!customer || !(cfg.pointValue > 0)) return 0;
        var points = Math.min(Math.floor(num('#pos-redeem')), customer.points || 0, Math.floor(M.clean(M.round2(net) / cfg.pointValue)));
        return points >= cfg.minRedeem ? points : 0;
    }
    function renderLoyalty(c) {
        var balance = customer && cfg.pointValue > 0 ? customer.points || 0 : 0;
        $('#row-loyalty').toggleClass('d-none', balance < cfg.minRedeem);
        $('#loyalty-balance').text(balance);
        var typed = Math.floor(num('#pos-redeem'));
        $('#loyalty-value').text(c.loyalty > 0 ? '-' + M.money(c.loyalty)
            : typed > 0 && typed < cfg.minRedeem ? t('أقل حاجة ', 'Min ') + cfg.minRedeem : '');
    }
    $('#pos-redeem').on('focus', function () { this.select(); }).on('change', function () {
        render();
        // Show what will really be used, not a number the server would refuse.
        var used = priceCart().points;
        if (cart.length && num(this) > used && (used > 0 || num(this) >= cfg.minRedeem)) $(this).val(used);
    });
    $('#btn-redeem-all').on('click', function () { $('#pos-redeem').val(customer ? customer.points : 0).trigger('change'); });

    // ---------- home delivery ----------
    var DELIVERY_FIELDS = { phone: '#dlv-phone', contactName: '#dlv-name', address: '#dlv-address', courierName: '#dlv-courier', fee: '#dlv-fee' };
    function deliveryOn() { return $('#pos-delivery-on').prop('checked'); }
    function readDelivery() {
        if (!deliveryOn()) return null;
        var d = {};
        $.each(DELIVERY_FIELDS, function (key, sel) { d[key] = $(sel).val().trim() || null; });
        d.phone = M.digits(d.phone).trim();
        d.fee = Math.max(0, num('#dlv-fee'));
        return d;
    }
    function setDelivery(on, values) {
        $('#pos-delivery-on').prop('checked', on);
        $('#pos-delivery, #tab-cod').toggleClass('d-none', !on);
        $.each(DELIVERY_FIELDS, function (key, sel) { $(sel).val(values && values[key] != null ? values[key] : key === 'fee' && on ? cfg.deliveryFee : ''); });
        if (on) setPayMode('cod');
        else if (payMode === 'cod') setPayMode('cash');
    }
    /** Fills only what is still empty: first from the last delivery, then from the customer card. */
    function suggestDelivery() {
        if (!deliveryOn() || (!customer && !$('#dlv-phone').val())) return;
        var who = customer;
        $.getJSON(cfg.lastDeliveryUrl, { customerId: who ? who.id : null, phone: M.digits($('#dlv-phone').val()).trim() }).done(function (last) {
            if (who !== customer || !deliveryOn()) return;
            last = last || {};
            function fill(sel, value) { if (value && !$(sel).val().trim()) $(sel).val(value); }
            fill('#dlv-phone', last.phone || (who && who.phone));
            fill('#dlv-name', last.contactName || (who && who.name));
            fill('#dlv-address', last.address || (who && who.address));
            saveDraft();
        });
    }
    $('#pos-delivery-on').on('change', function () {
        setDelivery(this.checked, null);
        if (this.checked) { suggestDelivery(); $('#dlv-phone').trigger('focus'); }
        render();
    });
    $('#dlv-phone').on('change', suggestDelivery);
    $('#pos-delivery input').on('change', function () { renderCod(priceCart().total); saveDraft(); });
    function renderCod(total) { $('#cod-total').text(M.money(total + num('#dlv-fee'))); }

    // ---------- monthly medicines ----------
    function loadRefill(customerId) {
        return $.getJSON(cfg.refillUrl, { id: customerId }).done(function (r) {
            customer = r.customer;
            M.postJson(cfg.refreshUrl, r.items.map(function (i) { return i.productId; })).done(function (products) {
                var byId = {}, missing = [];
                (products || []).forEach(function (p) { byId[p.productId] = p; });
                r.items.forEach(function (i) {
                    var p = byId[i.productId];
                    if (!p || (p.totalSellableBase <= 0 && !cfg.allowNegativeStock)) { missing.push((cfg.isRtl ? i.productNameAr : i.productNameEn) || i.productNameAr); return; }
                    if (cart.some(function (l) { return l.productId === i.productId; })) return;
                    var line = { productId: i.productId, unitId: i.unitId, qty: i.qty, discountPct: 0, priceOverride: null, batchId: null };
                    applyProduct(line, p);
                    cart.push(line);
                });
                selectedIdx = cart.length - 1;
                render();
                if (missing.length) showAlert(t('مفيش رصيد من: ', 'Out of stock: ') + missing.join('، '), 'warning');
                else if (!r.items.length) showAlert(t('العميل ده مالوش علاج شهري متسجل', 'No monthly medicines for this customer'), 'warning');
            });
        }).fail(function (xhr) { showAlert(M.errorOf(xhr, t('تعذر فتح العلاج الشهري', 'Could not load the monthly medicines')), 'danger'); });
    }
    $('#pos-customer-refill').on('click', function () { if (customer) loadRefill(customer.id); });

    // ---------- cart that survives a refresh or a power cut ----------
    function saveDraft() {
        try {
            if (!cart.length) { localStorage.removeItem(cfg.draftKey); return; }
            localStorage.setItem(cfg.draftKey, JSON.stringify(snapshot()));
        } catch (e) { }
    }
    function snapshot() {
        return {
            v: 2, lines: cart, discount: num('#pos-inv-discount'), customer: customer, heldId: activeHeldId, requestId: requestId,
            redeem: num('#pos-redeem'), delivery: readDelivery(), payMode: payMode
        };
    }
    function restore(state) {
        var lines = Array.isArray(state) ? state : (state && state.lines) || [];
        cart = lines.map(function (l) {
            return $.extend({ batches: [], stockUnits: [], refPrice: 0, refPriceFactor: 1, batchId: null, discountPct: 0, priceOverride: null }, l);
        });
        if (!Array.isArray(state)) {
            $('#pos-inv-discount').val(state.discount || 0);
            customer = state.customer || null;
            $('#pos-redeem').val(state.redeem || 0);
            setDelivery(!!state.delivery, state.delivery);
            if (state.delivery && state.payMode && state.payMode !== 'cod') setPayMode(state.payMode);
        }
        selectedIdx = cart.length - 1;
        cashEdited = false;
        render();
        refreshCart(false);
    }

    /** Re-reads price and stock for everything in the cart, and says what changed. */
    function refreshCart(quiet) {
        if (!cart.length) return $.Deferred().resolve().promise();
        var ids = cart.map(function (l) { return l.productId; }).filter(function (id, i, a) { return a.indexOf(id) === i; });
        return M.postJson(cfg.refreshUrl, ids).done(function (items) {
            var byId = {}, changed = [], gone = [];
            (items || []).forEach(function (p) { byId[p.productId] = p; });
            var before = priceCart();
            cart = cart.filter(function (l, i) {
                var p = byId[l.productId];
                if (!p) { gone.push(nameOf(l)); return false; }
                l._oldPrice = before.lines[i].allocs[0].price ? before.lines[i].unitPrice : null;
                applyProduct(l, p);
                return true;
            });
            var after = priceCart();
            cart.forEach(function (l, i) {
                if (l._oldPrice != null && l._oldPrice !== after.lines[i].unitPrice) changed.push(nameOf(l));
                delete l._oldPrice;
            });
            if (selectedIdx >= cart.length) selectedIdx = cart.length - 1;
            render();
            if (gone.length) showAlert(t('اتشال من السلة لأنه موقوف: ', 'Removed, no longer active: ') + gone.join('، '), 'warning');
            else if (changed.length && !quiet) showAlert(t('السعر اتحدّث: ', 'Price updated: ') + changed.join('، '), 'warning');
        });
    }

    function applyProduct(line, p) {
        line.code = p.code; line.nameAr = p.nameAr; line.nameEn = p.nameEn; line.taxRate = p.taxRate || 0;
        line.units = p.units; line.batches = p.batches || []; line.stockUnits = p.stockUnits || [];
        line.refPrice = p.refPrice; line.refPriceFactor = p.refPriceFactor;
        line.stockBase = p.totalSellableBase; line.nearestExpiry = p.nearestExpiry; line.hasNearExpiry = p.hasNearExpiry;
        if (!line.units.some(function (u) { return u.unitId === line.unitId; })) line.unitId = p.defaultUnitId;
        if (line.batchId && !line.batches.some(function (b) { return b.batchId === line.batchId; })) line.batchId = null;
    }

    // ---------- adding products ----------
    function addProduct(p, qty, unitId) {
        unitId = unitId || p.matchedUnitId || p.defaultUnitId;
        if (!p.units.some(function (u) { return u.unitId === unitId; })) unitId = p.defaultUnitId;
        qty = qty || 1;
        if (p.totalSellableBase <= 0 && !cfg.allowNegativeStock) {
            showAlert(nameOf(p) + ': ' + t('مفيش رصيد', 'out of stock'), 'warning', [
                { label: t('البدائل', 'Alternatives'), run: function () { openAlternatives(p.productId, p.nameAr); } },
                { label: t('سجّله في النواقص', 'Add to shortages'), run: function () { addShortage(p.productId, nameOf(p)); } }
            ]);
            return;
        }
        var line = cart.find(function (c) { return c.productId === p.productId && c.unitId === unitId && c.priceOverride == null && !c.batchId; });
        if (line) {
            line.qty = M.clean(line.qty + qty);
        } else {
            line = { productId: p.productId, unitId: unitId, qty: qty, discountPct: 0, priceOverride: null, batchId: null };
            cart.push(line);
        }
        applyProduct(line, p);
        selectedIdx = cart.indexOf(line);
        hideAlert();
        closeResults();
        render();
        scrollToSelected();
        $('#pos-search').trigger('focus');
    }

    function addById(productId, unitId) {
        M.postJson(cfg.refreshUrl, [productId]).done(function (items) {
            if (items && items[0]) addProduct(items[0], 1, unitId);
        });
    }

    function addShortage(productId, name) {
        M.postJson(cfg.shortageUrl, {
            productId: productId || null, itemName: name,
            customerName: customer ? customer.name : null, customerPhone: customer ? customer.phone : null
        }).done(function (r) {
            showAlert(t('اتسجّل في كشكول النواقص: ', 'Added to shortages: ') + name + (r.count > 1 ? ' (' + t('اتطلب ', 'asked ') + r.count + t(' مرات', ' times') + ')' : ''), 'success');
        }).fail(function (xhr) { showAlert(M.errorOf(xhr, t('تعذر التسجيل', 'Could not save')), 'danger'); });
        $('#pos-search').trigger('focus');
    }

    // ---------- search ----------
    var searchTimer = null, liveSeq = 0, results = [], resultsFor = '', activeResult = -1;

    /** "3*بنادول" or "3*622..." means three of it. */
    function parseQuery(text) {
        var q = M.digits(text).trim();
        var m = /^(\d+(?:\.\d+)?)\s*[*x×]\s*(.*)$/i.exec(q);
        var text2 = m ? m[2].trim() : q;
        // A barcode scanned while a name was still in the box: the scan wins.
        var scan = /\D(\d{8,14})$/.exec(text2);
        if (scan && !M.isInvoiceNumber(text2)) text2 = scan[1];
        return { qty: m ? parseFloat(m[1]) || 1 : 1, text: text2 };
    }

    function closeResults() {
        liveSeq++;
        clearTimeout(searchTimer);
        $('#pos-search-results').addClass('d-none').empty();
        results = []; resultsFor = ''; activeResult = -1;
    }

    function highlight() {
        var $items = $('#pos-search-results .pos-search-item').removeClass('active');
        if (activeResult >= 0) {
            var el = $items.eq(activeResult).addClass('active')[0];
            if (el) el.scrollIntoView({ block: 'nearest' });
        }
    }

    function showResults(items, query) {
        var $res = $('#pos-search-results').empty();
        results = items; resultsFor = query.text; activeResult = items.length ? 0 : -1;
        items.forEach(function (p) {
            var unit = p.units.find(function (u) { return u.unitId === p.defaultUnitId; }) || p.units[0];
            var inStock = p.totalSellableBase > 0;
            var $info = $('<div class="flex-grow-1 min-w-0">')
                .append($('<div class="fw-semibold text-truncate">').text(nameOf(p)))
                .append($('<div class="small text-secondary">').text(p.code + (p.nearestExpiry ? ' · ' + t('أقرب صلاحية ', 'exp ') + p.nearestExpiry.slice(0, 7) : '') + (p.shelf ? ' · ' + t('رف ', 'Shelf ') + p.shelf : '')));
            var $stock = $('<span class="pos-stock">').addClass(inStock ? (p.hasNearExpiry ? 'is-near' : 'is-ok') : 'is-out')
                .text(inStock ? M.packs(p.totalSellableBase, p.stockUnits) : t('نفد', 'Out'));
            var $price = $('<span class="pos-result-price">').text(unit ? M.money(unit.sellPrice) : '')
                .append($('<small class="text-secondary d-block">').text(unit ? unit.name : ''));
            var $alt = $('<button type="button" class="btn btn-sm btn-outline-primary py-0 px-1">').text(t('بدائل', 'Alt'))
                .on('click', function (e) { e.stopPropagation(); closeResults(); openAlternatives(p.productId, p.nameAr); });
            $('<div class="list-group-item list-group-item-action pos-search-item" role="option">')
                .append($info, $stock, $price, $alt)
                .on('click', function () { $('#pos-search').val(''); addProduct(p, query.qty); })
                .appendTo($res);
        });
        $res.toggleClass('d-none', !items.length);
        highlight();
    }

    function notFound(query) {
        showAlert(t('الصنف مش موجود: ', 'Not found: ') + query.text, 'warning',
            /^\d+$/.test(query.text) ? [] : [{ label: t('سجّله في النواقص', 'Add to shortages'), run: function () { addShortage(null, query.text); } }]);
    }

    function submitSearch() {
        clearTimeout(searchTimer);
        var query = parseQuery($('#pos-search').val());
        if (!query.text) return;
        if (cfg.canReturn && M.isInvoiceNumber(query.text)) {
            window.location.href = cfg.returnUrl + '?q=' + encodeURIComponent(query.text);
            return;
        }
        // The list on screen answers this exact text: take the highlighted row.
        if (results.length && resultsFor === query.text && activeResult >= 0) {
            $('#pos-search').val('');
            addProduct(results[activeResult], query.qty);
            return;
        }
        // Clear at once so the next scan starts clean while this one is still being looked up.
        var typed = $('#pos-search').val();
        closeResults();
        $('#pos-search').val('');
        $.getJSON(cfg.searchUrl, { q: query.text, limit: 15 }).done(function (items) {
            items = items || [];
            if (!items.length) { notFound(query); return; }
            if (items.length === 1 || items[0].isExactMatch) { addProduct(items[0], query.qty); return; }
            if (!$('#pos-search').val()) {
                $('#pos-search').val(typed);
                showResults(items, query);
            }
        }).fail(function () { showAlert(t('تعذر البحث، جرّب تاني', 'Search failed, try again'), 'danger'); });
    }

    $('#pos-search').on('input', function () {
        clearTimeout(searchTimer);
        var query = parseQuery($(this).val());
        if (query.text.length < 2) { closeResults(); return; }
        searchTimer = setTimeout(function () {
            var seq = ++liveSeq;
            $.getJSON(cfg.searchUrl, { q: query.text, limit: 15 }).done(function (items) {
                if (seq === liveSeq) showResults(items || [], query);
            });
        }, 160);
    }).on('keydown', function (e) {
        var down = e.key === 'ArrowDown', up = e.key === 'ArrowUp';
        if (e.key === 'Enter') { e.preventDefault(); submitSearch(); return; }
        if ((down || up) && results.length) {
            e.preventDefault();
            activeResult = (activeResult + (down ? 1 : -1) + results.length) % results.length;
            highlight();
            return;
        }
        // Empty search box: the keyboard drives the selected cart line.
        if ($(this).val() || !cart.length) return;
        if (down || up) {
            e.preventDefault();
            selectedIdx = Math.min(cart.length - 1, Math.max(0, selectedIdx + (down ? 1 : -1)));
            render(); scrollToSelected();
        } else if (e.key === '+' || e.key === '-') {
            e.preventDefault();
            changeQty(selectedIdx, e.key === '+' ? 1 : -1);
        } else if (e.key === 'Delete') {
            e.preventDefault();
            removeLine(selectedIdx);
        }
    }).trigger('focus');

    $(document).on('click', function (e) {
        if (!$(e.target).closest('.pos-search-wrap').length) closeResults();
        if (!$(e.target).closest('.pos-customer').length) $('#pos-customer-results').addClass('d-none').empty();
    });

    // ---------- cart ----------
    function changeQty(idx, delta) {
        var item = cart[idx];
        if (!item) return;
        var next = M.clean(item.qty + delta);
        if (next > 0) { item.qty = next; render(); }
    }
    function removeLine(idx) {
        if (!cart[idx]) return;
        cart.splice(idx, 1);
        if (selectedIdx >= cart.length) selectedIdx = cart.length - 1;
        render();
        $('#pos-search').trigger('focus');
    }
    function cycleUnit() {
        var item = cart[selectedIdx];
        if (!item || item.units.length < 2) return;
        var i = item.units.findIndex(function (u) { return u.unitId === item.unitId; });
        item.unitId = item.units[(i + 1) % item.units.length].unitId;
        item.priceOverride = null;
        render();
    }
    function scrollToSelected() {
        var row = $('#pos-cart-body tr').eq(selectedIdx)[0];
        if (row) row.scrollIntoView({ block: 'nearest' });
    }
    function iconButton(icon, cls, title, run) {
        return $('<button type="button" class="btn btn-sm btn-link p-0">').addClass(cls).attr({ title: title, 'aria-label': title })
            .append($('<i class="bi">').addClass(icon)).on('click', function (e) { e.stopPropagation(); run(); });
    }

    function lineMeta(item, priced) {
        var $meta = $('<div class="pos-line-meta">');
        var left = (item.stockBase || 0);
        $('<span class="pos-stock">').addClass(left <= 0 || priced.shortBase > 0 ? 'is-out' : item.hasNearExpiry ? 'is-near' : 'is-ok')
            .text(t('الرصيد: ', 'Stock: ') + M.packs(left, item.stockUnits)).appendTo($meta);

        if (item.batches.length > 1) {
            var $sel = $('<select class="pos-batch-select">').attr('aria-label', t('التشغيلة', 'Batch'))
                .append($('<option value="">').text(t('الأقرب انتهاءً', 'First to expire')));
            item.batches.forEach(function (b) {
                $sel.append($('<option>').val(b.batchId).text(
                    (b.expiryDate ? b.expiryDate.slice(0, 7) : b.batchNo) + ' · ' + M.packs(b.qtyBase, item.stockUnits) + ' · ' + M.money(b.sellPrice)));
            });
            $sel.val(item.batchId || '').on('click', function (e) { e.stopPropagation(); }).on('change', function () {
                item.batchId = $(this).val() || null;
                render();
            }).appendTo($meta);
        } else if (item.nearestExpiry) {
            $('<span>').text(t('صلاحية ', 'exp ') + item.nearestExpiry.slice(0, 7)).appendTo($meta);
        }
        if (priced.shortBase > 0) {
            $('<span class="text-danger fw-semibold">').text(t('ناقص ', 'Short ') + M.packs(priced.shortBase, item.stockUnits)).appendTo($meta);
        }
        if (priced.fractional) {
            $('<span class="text-danger fw-semibold">').text(t('الكمية مش بتساوي عدد صحيح، غيّر الوحدة', 'Not a whole quantity, change the unit')).appendTo($meta);
        }
        if (priced.mixedPrice) {
            var unit = unitOf(item);
            $('<span class="text-warning-emphasis">').text(t('بسعرين: ', 'Two prices: ') + priced.allocs.map(function (a) {
                return M.clean(Math.round(a.qtyBase / unit.factor * 1000) / 1000) + '×' + M.money(a.unitPrice);
            }).join(' + ')).appendTo($meta);
        }
        return $meta;
    }

    function cartRow(item, idx, priced) {
        var $tr = $('<tr>').toggleClass('table-active', idx === selectedIdx).toggleClass('pos-line-short', priced.shortBase > 0 && !cfg.allowNegativeStock)
            .on('click', function () {
                selectedIdx = idx;
                $('#pos-cart-body tr').removeClass('table-active');
                $tr.addClass('table-active');
            });

        var $unit = $('<select class="form-select form-select-sm">').attr('aria-label', t('الوحدة', 'Unit'));
        item.units.forEach(function (u) { $unit.append($('<option>').val(u.unitId).text(u.name)); });
        $unit.val(item.unitId).on('change', function () { item.unitId = $(this).val(); item.priceOverride = null; render(); });

        var $qty = $('<input type="number" min="0.001" step="any" class="pos-qty-input">').attr('aria-label', t('الكمية', 'Qty')).val(item.qty)
            .on('focus', function () { this.select(); })
            .on('change', function () {
                var v = parseFloat(M.digits($(this).val()));
                item.qty = v > 0 ? M.clean(v) : 1;
                render();
            })
            .on('keydown', function (e) {
                if (e.key === 'Enter') { e.preventDefault(); $(this).trigger('change'); $('#pos-search').trigger('focus'); }
            });
        var $stepper = $('<div class="pos-qty-stepper">').append(
            $('<button type="button">').text('-').attr('aria-label', t('أقل', 'Less')).on('click', function (e) { e.stopPropagation(); selectedIdx = idx; changeQty(idx, -1); }),
            $qty,
            $('<button type="button">').text('+').attr('aria-label', t('أكتر', 'More')).on('click', function (e) { e.stopPropagation(); selectedIdx = idx; changeQty(idx, 1); }));

        var $price = $('<input type="number" min="0" step="0.01" class="form-control form-control-sm text-end">').attr('aria-label', t('السعر', 'Price'))
            .val(M.money(priced.unitPrice)).prop('readonly', !cfg.canPriceOverride)
            .on('change', function () {
                var v = parseFloat(M.digits($(this).val()));
                item.priceOverride = v >= 0 ? M.round2(v) : null;
                render();
            });
        var $disc = $('<input type="number" min="0" step="0.5" class="form-control form-control-sm text-end">').attr({ max: cfg.maxDiscountPct, 'aria-label': t('خصم %', 'Disc %') })
            .val(item.discountPct || 0).prop('disabled', cfg.maxDiscountPct <= 0)
            .on('change', function () {
                item.discountPct = Math.min(Math.max(parseFloat(M.digits($(this).val())) || 0, 0), cfg.maxDiscountPct);
                render();
            });

        return $tr.append(
            $('<td class="text-center text-secondary small">').text(idx + 1),
            $('<td>').append($('<div class="fw-semibold">').text(nameOf(item)), lineMeta(item, priced)),
            $('<td>').append($unit),
            $('<td class="text-center">').append($stepper),
            $('<td>').append($price),
            $('<td>').append($disc),
            $('<td class="fw-bold text-end">').text(M.money(priced.net)),
            $('<td class="text-center text-nowrap">').append(
                iconButton('bi-arrow-left-right', 'text-primary me-2', t('بدائل', 'Alternatives'), function () { openAlternatives(item.productId, item.nameAr); }),
                iconButton('bi-x-lg', 'text-danger', t('حذف', 'Remove'), function () { removeLine(idx); })));
    }

    function render() {
        var c = priceCart();
        var $body = $('#pos-cart-body').empty();
        if (!cart.length) {
            selectedIdx = -1;
            $body.append($('<tr>').append($('<td colspan="8" class="text-center text-secondary py-5">')
                .append('<i class="bi bi-upc-scan d-block fs-2 mb-2 opacity-50"></i>')
                .append(document.createTextNode(t('السلة فاضية. امسح باركود أو ابحث عن صنف', 'Cart is empty. Scan a barcode or search')))));
        }
        cart.forEach(function (item, idx) { $body.append(cartRow(item, idx, c.lines[idx])); });

        $('#sum-items').text(cart.length);
        $('#sum-subtotal').text(M.money(c.subtotal));
        $('#sum-discount').text('-' + M.money(c.discount));
        $('#row-discount').toggleClass('d-none', c.discount === 0);
        $('#sum-tax').text(M.money(c.tax));
        $('#row-tax').toggleClass('d-none', c.tax === 0);
        $('#sum-rounding').text(M.money(c.rounding));
        $('#row-rounding').toggleClass('d-none', c.rounding === 0);
        $('#sum-total').text(M.money(c.total));
        if (!cashEdited) $('#pay-cash-tendered').val(M.money(c.total));
        renderLoyalty(c);
        renderCod(c.total);
        renderChange(c.total);
        renderCustomer(c.total);
        renderLastSale();
        renderExchange(c.total);
        saveDraft();
    }

    // ---------- payment ----------
    function renderChange(due) {
        var diff = 0;
        if (payMode === 'cash') diff = M.round2(num('#pay-cash-tendered') - due);
        else if (payMode === 'split') diff = M.round2(num('#split-cash') + num('#split-card') + num('#split-wallet') + num('#split-credit') - due);
        var short = diff < 0 && due > 0;
        $('#change-bar').toggleClass('is-short', short);
        $('#change-label').text(short ? t('المتبقي للسداد', 'Remaining') : t('الباقي للعميل', 'Change due'));
        $('#change-value').text(M.money(Math.abs(diff)));
    }
    function updateChange() { var total = priceCart().total; renderChange(total); renderCustomer(total); }

    function setPayMode(mode) {
        payMode = mode;
        $('.pos-pay-tab').each(function () { $(this).toggleClass('active', $(this).data('mode') === mode); });
        $('.pay-pane').addClass('d-none');
        $('#pane-' + mode).removeClass('d-none');
        if (mode === 'split' && !num('#split-cash') && !num('#split-card') && !num('#split-wallet') && !num('#split-credit')) {
            $('#split-cash').val(M.money(priceCart().total));
        }
        updateChange();
        if (mode === 'credit' && !customer) $('#pos-customer-search').trigger('focus');
    }
    $('.pos-pay-tab').on('click', function () { setPayMode($(this).data('mode')); });
    $('#pay-cash-tendered').on('input', function () { cashEdited = true; updateChange(); }).on('focus', function () { this.select(); });
    $('#split-cash, #split-card, #split-wallet, #split-credit').on('input', updateChange).on('focus', function () { this.select(); });
    $('.quick-cash').on('click', function () {
        var exact = $(this).data('mode') === 'exact';
        cashEdited = !exact;
        $('#pay-cash-tendered').val(M.money(exact ? priceCart().total : parseFloat($(this).data('amount'))));
        updateChange();
    });
    $('#pos-inv-discount').on('change', function () {
        $(this).val(Math.min(Math.max(num(this), 0), cfg.maxDiscountPct));
        render();
    });

    // ---------- customer ----------
    function creditPart() { return payMode === 'credit' ? priceCart().total : payMode === 'split' ? num('#split-credit') : 0; }

    function renderCustomer() {
        $('#pos-customer-pick').toggleClass('d-none', !!customer);
        $('#pos-customer-card').toggleClass('d-none', !customer);
        if (!customer) return;
        $('#pos-customer-name').text(customer.name + (customer.phone ? ' · ' + customer.phone : ''));
        var info = [], bad = false, credit = creditPart();
        if (customer.currentBalance > 0) info.push(t('عليه ', 'Owes ') + M.money(customer.currentBalance));
        else if (customer.currentBalance < 0) info.push(t('ليه ', 'In credit ') + M.money(-customer.currentBalance));
        if (credit > 0 && !customer.allowCredit) { info.push(t('الآجل مش مسموح للعميل ده', 'Credit is not allowed')); bad = true; }
        else if (customer.allowCredit && customer.creditLimit != null) {
            var room = M.round2(customer.creditLimit - customer.currentBalance);
            info.push(t('المتاح آجل ', 'Credit left ') + M.money(Math.max(0, room)));
            bad = credit > room;
        }
        if (customer.points > 0 && cfg.pointValue > 0) info.push(customer.points + t(' نقطة', ' points'));
        $('#pos-customer-refill').toggleClass('d-none', !(customer.dueRefills > 0))
            .text(t('ميعاد علاجه الشهري: ضيف ', 'Monthly medicines due: add ') + customer.dueRefills);
        $('#pos-customer-info').text(info.join(' · ')).toggleClass('text-danger', bad).toggleClass('text-secondary', !bad);
    }

    var customerTimer = null, customerSeq = 0;
    $('#pos-customer-search').on('input focus', function () {
        clearTimeout(customerTimer);
        var q = M.digits($(this).val()).trim();
        customerTimer = setTimeout(function () {
            var seq = ++customerSeq;
            $.getJSON(cfg.searchCustomersUrl, { q: q, limit: 10 }).done(function (list) {
                if (seq === customerSeq && $('#pos-customer-search').is(':focus')) showCustomers(list || [], q);
            });
        }, 180);
    }).on('keydown', function (e) {
        if (e.key === 'Enter') { e.preventDefault(); $('#pos-customer-results button').first().trigger('click'); }
    });
    function showCustomers(list, q) {
        var $res = $('#pos-customer-results').empty();
        list.forEach(function (c) {
            $('<button type="button" class="list-group-item list-group-item-action py-1">')
                .append($('<span class="fw-semibold">').text(c.name), $('<small class="text-secondary ms-2">').text(c.phone || c.code))
                .on('click', function () { pickCustomer(c); }).appendTo($res);
        });
        if (q && cfg.canAddCustomer) {
            $('<button type="button" class="list-group-item list-group-item-action py-1 text-primary">').text(t('+ عميل جديد: ', '+ New customer: ') + q)
                .on('click', function () {
                    var isPhone = /^\+?\d{6,}$/.test(q);
                    $('#new-customer-name').val(isPhone ? '' : q);
                    $('#new-customer-phone').val(isPhone ? q : '');
                    customerModal.show();
                }).appendTo($res);
        }
        $res.toggleClass('d-none', !$res.children().length);
    }
    function pickCustomer(c) {
        customer = c;
        $('#pos-customer-search').val('');
        $('#pos-customer-results').addClass('d-none').empty();
        $('#pos-redeem').val('0');
        render();
        suggestDelivery();
        $('#pos-search').trigger('focus');
    }
    $('#pos-customer-clear').on('click', function () { customer = null; $('#pos-redeem').val('0'); render(); });
    var customerModalEl = document.getElementById('customerModal');
    var customerModal = new bootstrap.Modal(customerModalEl);
    // AdminLTE focuses [autofocus] when a dialog opens, and what was focused before when it closes.
    customerModalEl.addEventListener('show.bs.modal', function () {
        var phoneNext = !!$('#new-customer-name').val();
        $('#new-customer-name').prop('autofocus', !phoneNext);
        $('#new-customer-phone').prop('autofocus', phoneNext);
    });
    customerModalEl.addEventListener('hidden.bs.modal', function () {
        setTimeout(function () { $('#pos-search').trigger('focus'); }, 0);
    });
    $('#new-customer-form').on('submit', function (e) {
        e.preventDefault();
        var $btn = $(this).find('[type=submit]').prop('disabled', true);
        M.postJson(cfg.addCustomerUrl, { name: $('#new-customer-name').val(), phone: M.digits($('#new-customer-phone').val()) })
            .done(function (c) { customerModal.hide(); pickCustomer(c); })
            .fail(function (xhr) { $('#new-customer-error').text(M.errorOf(xhr, t('تعذر الحفظ', 'Could not save'))); })
            .always(function () { $btn.prop('disabled', false); });
    });

    // ---------- checkout ----------
    function buildPayments(total) {
        if (total <= 0) return [];
        if (payMode === 'cod') return [{ method: 'cod', amount: total }];
        if (payMode === 'cash') {
            var cash = num('#pay-cash-tendered') || total;
            if (cash < total) { $('#pay-cash-tendered').trigger('focus'); return t('المدفوع أقل من الإجمالي', 'Cash is less than the total'); }
            return [{ method: 'cash', amount: cash }];
        }
        if (payMode === 'card') return [{ method: 'card', amount: total, reference: $('#pay-card-ref-only').val().trim() || null }];
        if (payMode === 'credit') return [{ method: 'credit', amount: total }];
        var ref = $('#split-ref').val().trim() || null;
        return [['cash', '#split-cash'], ['card', '#split-card'], ['wallet', '#split-wallet'], ['credit', '#split-credit']]
            .map(function (p) { return { method: p[0], amount: num(p[1]), reference: p[0] === 'card' || p[0] === 'wallet' ? ref : null }; })
            .filter(function (p) { return p.amount > 0; });
    }

    function checkout(approval) {
        if (submitting) return;
        if (!cfg.hasOpenShift) { showAlert(t('افتح وردية الأول علشان تبيع', 'Open a shift first'), 'warning'); return; }
        // F10 while still typing in a quantity or price: take that value first.
        if (document.activeElement && $(document.activeElement).closest('#pos-cart-body').length) document.activeElement.blur();
        if (!cart.length) { showAlert(t('السلة فاضية', 'Cart is empty'), 'warning'); return; }

        var c = priceCart();
        if (c.lines.some(function (l) { return l.fractional; })) { showAlert(t('في كمية مش صحيحة، غيّر الوحدة', 'A quantity is not whole, change its unit'), 'warning'); return; }
        if (c.hasShort && !cfg.allowNegativeStock) { showAlert(t('في صنف كميته أكبر من الرصيد', 'A line is above the available stock'), 'warning'); return; }
        var payments = buildPayments(c.total);
        if (typeof payments === 'string') { showAlert(payments, 'warning'); return; }
        if (payments.some(function (p) { return p.method === 'credit'; }) && !customer) {
            showAlert(t('اختار العميل للبيع الآجل', 'Select a customer for credit'), 'warning');
            $('#pos-customer-search').trigger('focus');
            return;
        }
        var delivery = readDelivery();
        if (delivery && (!delivery.phone || !delivery.address)) {
            showAlert(t('اكتب موبايل وعنوان التوصيل', 'Enter the delivery phone and address'), 'warning');
            $(delivery.phone ? '#dlv-address' : '#dlv-phone').trigger('focus');
            return;
        }

        submitting = true;
        $('#btn-checkout').prop('disabled', true);
        M.postJson(cfg.checkoutUrl, {
            branchId: cfg.branchId,
            customerId: customer ? customer.id : null,
            invoiceDiscountPercent: num('#pos-inv-discount'),
            invoiceDiscountAmount: 0,
            notes: null,
            heldCartId: activeHeldId,
            clientRequestId: requestId,
            // Below-zero stock is priced by the server from a batch this screen cannot see.
            expectedTotal: c.hasShort ? null : c.total,
            lines: cart.map(function (l) {
                return { productId: l.productId, unitId: l.unitId, qty: l.qty, discountPercent: l.discountPct || 0, unitPriceOverride: l.priceOverride, preferredBatchId: l.batchId };
            }),
            payments: payments,
            redeemPoints: c.points,
            delivery: delivery,
            approval: approval || null
        }).done(function (sale) {
            if (activeHeldId) removeHeldRow(activeHeldId);
            lastSale = { id: sale.id, number: sale.number, total: sale.total, change: sale.changeDue };
            try { sessionStorage.setItem(cfg.draftKey + '.last', JSON.stringify(lastSale)); } catch (e) { }
            clearExchange();
            resetCart();
            printReceipt(sale.id);
            if (!c.hasShort && sale.total !== c.total) {
                // An earlier attempt reached the server although its answer was lost, and the cart was edited since.
                showAlert(t('الفاتورة دي كانت اتسجلت قبل التعديل برقم ', 'Already saved before your edit as ') + sale.number + t(' بإجمالي ', ', total ') + M.money(sale.total), 'warning');
            } else {
                showAlert(t('تم حفظ الفاتورة ', 'Saved ') + sale.number, 'success');
            }
        }).fail(function (xhr) {
            var code = (xhr.responseJSON && xhr.responseJSON.code) || '';
            if (M.needsApproval(xhr) && cfg.approvers.length) {
                M.askApproval(cfg.approvers, M.errorOf(xhr, '')).done(checkout);
                return;
            }
            showAlert(xhr.status === 0
                ? t('السيرفر مش بيرد. السلة محفوظة، دوس تأكيد تاني ومش هتتكرر', 'Server not responding. The cart is kept; confirm again, it will not post twice')
                : M.errorOf(xhr, t('تعذر حفظ الفاتورة', 'Could not save the invoice')), 'danger');
            if (code === 'sales.total_changed' || code.indexOf('inventory.') === 0) refreshCart(true);
        }).always(function () {
            submitting = false;
            $('#btn-checkout').prop('disabled', !cfg.hasOpenShift);
        });
    }
    $('#btn-checkout').on('click', function () { checkout(); });

    function resetCart() {
        cart = []; customer = null; activeHeldId = null; cashEdited = false; requestId = M.newId();
        $('#pos-inv-discount, #pos-redeem').val('0');
        setDelivery(false, null);
        $('#pay-card-ref-only, #split-ref').val('');
        $('#split-cash, #split-card, #split-wallet, #split-credit').val('0');
        setPayMode('cash');
        render();
        $('#pos-search').trigger('focus');
    }

    // ---------- after the sale ----------
    function printReceipt(id) {
        var terminal = $('#pos-terminal').val();
        if (terminal) {
            M.postJson(cfg.printAgentUrl, { invoiceId: id, terminalName: terminal, printerName: null })
                .fail(function () { printInBrowser(id); });
        } else {
            printInBrowser(id);
        }
    }
    function printInBrowser(id) {
        // A hidden frame: no pop-up window to close, and nothing for a pop-up blocker to stop.
        $('#receipt-frame').remove();
        $('<iframe id="receipt-frame" class="pos-receipt-frame" aria-hidden="true" tabindex="-1">')
            .attr('src', cfg.receiptBaseUrl + '/' + id + '?autoprint=true&embed=true').appendTo('body');
    }
    function renderLastSale() {
        $('#last-sale').toggleClass('d-none', !lastSale).toggleClass('is-big', !cart.length);
        if (!lastSale) return;
        $('#last-sale-number').text(lastSale.number);
        $('#last-sale-total').text(M.money(lastSale.total));
        $('#last-sale-change').text(M.money(lastSale.change));
    }
    $('#last-sale-print').on('click', function () { if (lastSale) printReceipt(lastSale.id); });
    $('#last-sale-return').on('click', function () { if (lastSale) window.location.href = cfg.returnUrl + '?invoiceId=' + lastSale.id; });

    // ---------- exchange: a return was just refunded, the customer takes something else ----------
    function renderExchange(total) {
        $('#exchange-bar').toggleClass('d-none', !exchange);
        if (!exchange) return;
        var diff = M.round2(total - exchange.amount);
        $('#exchange-text').text(t('استبدال: مرتجع ', 'Exchange: return ') + exchange.number + ' = ' + M.money(exchange.amount));
        $('#exchange-diff').text(diff >= 0
            ? t('ياخد الكاشير من العميل ', 'Collect ') + M.money(diff)
            : t('يرجّع الكاشير للعميل ', 'Give back ') + M.money(-diff));
    }
    function clearExchange() { exchange = null; try { sessionStorage.removeItem(EXCHANGE_KEY); } catch (e) { } }
    $('#exchange-clear').on('click', function () { clearExchange(); render(); });

    // ---------- held carts ----------
    var heldModal = new bootstrap.Modal(document.getElementById('heldModal'));
    function heldLabel() {
        if (customer) return customer.name;
        return nameOf(cart[0]).slice(0, 60) + (cart.length > 1 ? ' +' + (cart.length - 1) : '');
    }
    function updateHeldCount() {
        var count = $('#held-carts-list [data-held-row]').length;
        $('#held-count').text(count);
        $('#held-empty-msg').toggleClass('d-none', count > 0);
    }
    function removeHeldRow(id) { $('[data-held-row="' + id + '"]').remove(); updateHeldCount(); }
    function heldRow(h) {
        return $('<div class="list-group-item d-flex justify-content-between align-items-center py-2">').attr('data-held-row', h.id).data('payload', h.payload).append(
            $('<button type="button" class="btn btn-link btn-sm text-start p-0 text-decoration-none btn-resume-held">')
                .append('<i class="bi bi-play-circle me-1"></i>', document.createTextNode(h.label)),
            $('<button type="button" class="btn btn-sm btn-outline-danger py-0 px-1 btn-delete-held">').attr('aria-label', t('حذف', 'Delete')).append('<i class="bi bi-x"></i>'));
    }
    function holdCart() {
        if (!cart.length) { showAlert(t('السلة فاضية', 'Cart is empty'), 'warning'); return $.Deferred().reject().promise(); }
        return M.postJson(cfg.holdUrl, { branchId: cfg.branchId, label: heldLabel(), payload: JSON.stringify(snapshot()), replacesId: activeHeldId }).done(function (h) {
            if (activeHeldId) removeHeldRow(activeHeldId);
            $('#held-carts-list').prepend(heldRow(h));
            updateHeldCount();
            resetCart();
            showAlert(t('اتعلّقت: ', 'Held: ') + h.label, 'success');
        }).fail(function (xhr) { showAlert(M.errorOf(xhr, t('تعذر التعليق', 'Could not hold')), 'danger'); });
    }
    cfg.heldCarts.forEach(function (h) { $('#held-carts-list').append(heldRow(h)); });
    updateHeldCount();
    $('#btn-hold-cart').on('click', holdCart);
    $(document).on('click', '.btn-resume-held', function () {
        var $row = $(this).closest('[data-held-row]');
        var id = $row.attr('data-held-row'), payload = $row.data('payload');
        // Never throw away the cart on screen: park it first.
        (cart.length && activeHeldId !== id ? holdCart() : $.Deferred().resolve().promise()).done(function () {
            try {
                activeHeldId = id;
                requestId = M.newId();
                restore(JSON.parse(payload || '[]'));
                heldModal.hide();
                $('#pos-search').trigger('focus');
            } catch (e) { activeHeldId = null; showAlert(t('تعذر فتح الفاتورة المعلقة', 'Could not open the held cart'), 'danger'); }
        });
    });
    $(document).on('click', '.btn-delete-held', function () {
        var id = $(this).closest('[data-held-row]').attr('data-held-row');
        $.post(cfg.deleteHeldUrl + '?id=' + encodeURIComponent(id)).done(function () {
            removeHeldRow(id);
            if (activeHeldId === id) { activeHeldId = null; saveDraft(); }
        }).fail(function (xhr) { showAlert(M.errorOf(xhr, t('تعذر الحذف', 'Could not delete')), 'danger'); });
    });
    $('#btn-clear-cart').on('click', function () {
        if (!cart.length) return;
        var kept = snapshot(), total = priceCart().total;
        function log(restored) {
            M.postJson(cfg.logCartUrl, { restored: restored, amount: total, items: kept.lines.map(function (l) { return nameOf(l) + ' × ' + l.qty; }).join('، ') });
        }
        log(false);
        resetCart();
        showAlert(t('السلة اتمسحت', 'Cart cleared'), 'success', [{
            label: t('تراجع', 'Undo'),
            run: function () { log(true); activeHeldId = kept.heldId; requestId = kept.requestId; restore(kept); }
        }]);
    });

    // ---------- print terminal and drawer ----------
    var savedTerminal = localStorage.getItem(TERMINAL_KEY);
    if (savedTerminal && $('#pos-terminal option[value="' + CSS.escape(savedTerminal) + '"]').length) $('#pos-terminal').val(savedTerminal);
    $('#pos-terminal').on('change', function () { localStorage.setItem(TERMINAL_KEY, $(this).val() || ''); });
    $('#btn-refresh-terminals').on('click', function () {
        $.getJSON(cfg.terminalsUrl).done(function (list) {
            var $sel = $('#pos-terminal'), cur = $sel.val();
            $sel.find('option:not(:first)').remove();
            (list || []).forEach(function (x) { $sel.append($('<option>').val(x.terminalName).text(x.terminalName + ' (' + x.printers.length + ')')); });
            if (cur && $sel.find('option[value="' + CSS.escape(cur) + '"]').length) $sel.val(cur);
        });
    });
    $('#btn-open-drawer').on('click', function () {
        var terminal = $('#pos-terminal').val();
        if (!terminal) { showAlert(t('اختار جهاز طباعة متصل الأول', 'Select a connected print terminal first'), 'warning'); return; }
        M.postJson(cfg.drawerUrl, { terminalName: terminal, printerName: null })
            .done(function () { showAlert(t('اتبعت أمر فتح الدرج', 'Drawer command sent'), 'success'); })
            .fail(function (xhr) { showAlert(M.errorOf(xhr, t('تعذر فتح الدرج', 'Could not open the drawer')), 'danger'); });
    });

    // ---------- alternatives ----------
    var altModal = new bootstrap.Modal(document.getElementById('altModal'));
    function altSection(title, badge, items) {
        if (!items || !items.length) return null;
        var $list = $('<div class="list-group list-group-flush border rounded">');
        items.forEach(function (it) {
            var own = it.inPharmacyCatalog && it.productId;
            var inStock = it.totalSellableBase > 0;
            var $right = $('<div class="d-flex align-items-center gap-2">');
            if (it.sellPrice != null) $right.append($('<span class="small fw-bold">').text(M.money(it.sellPrice)));
            $right.append($('<span class="pos-stock">').addClass(!own ? '' : inStock ? (it.hasNearExpiry ? 'is-near' : 'is-ok') : 'is-out')
                .text(!own ? t('مش في الصيدلية', 'Not stocked') : inStock ? M.packs(it.totalSellableBase, it.units) : t('نفد', 'Out')));
            if (own && it.units && it.units.length && inStock) {
                $('<button type="button" class="btn btn-sm btn-primary py-0 px-2">').text(t('+ للسلة', '+ Add'))
                    .on('click', function () { altModal.hide(); addById(it.productId, it.defaultUnitId); }).appendTo($right);
            } else {
                $('<button type="button" class="btn btn-sm btn-outline-secondary py-0 px-2">').text(t('نواقص', 'Shortage'))
                    .on('click', function () { altModal.hide(); addShortage(own ? it.productId : null, nameOf(it)); }).appendTo($right);
            }
            $list.append($('<div class="list-group-item d-flex justify-content-between align-items-center py-2">').append(
                $('<div>').append($('<div class="fw-semibold small">').text(nameOf(it)),
                    $('<div class="text-secondary small">').text((it.genericName || '') + (it.nearestExpiry ? ' · ' + it.nearestExpiry : ''))), $right));
        });
        return $('<div class="mb-3">').append(
            $('<div class="fw-bold small mb-1">').append($('<span class="badge me-1">').addClass(badge).text(items.length), document.createTextNode(title)), $list);
    }
    function fetchAlternatives(productId, query) {
        $('#alt-body').html('<div class="text-center text-secondary py-3 small">...</div>');
        $('#alt-meta').empty();
        $('#alt-notice').addClass('d-none').text('');
        $.getJSON(cfg.alternativesUrl, { productId: productId || null, q: query || '', includeOnline: true }).done(function (res) {
            if (res.activeIngredient) $('#alt-meta').append($('<span class="badge text-bg-primary me-1">').text(res.activeIngredient));
            if (res.therapeuticClass) $('#alt-meta').append($('<span class="badge text-bg-light border text-dark">').text(res.therapeuticClass));
            if (res.notice) $('#alt-notice').removeClass('d-none').text(res.notice);
            var sections = [
                altSection(t('المثائل (نفس المادة الفعالة)', 'Exact generics'), 'text-bg-success', res.exactGenerics),
                altSection(t('البدائل العلاجية (لمراجعة الصيدلي)', 'Therapeutic alternatives (review)'), 'text-bg-warning', res.therapeuticAlternatives)
            ].filter(Boolean);
            $('#alt-body').empty().append(sections.length ? sections
                : $('<div class="text-center text-secondary py-3 small">').text(t('مفيش بدائل مطابقة', 'No matching alternatives')));
        }).fail(function () { $('#alt-body').empty().append($('<div class="text-danger py-3 small">').text(t('تعذر البحث', 'Search failed'))); });
    }
    function openAlternatives(productId, label) {
        $('#alt-search-input').val(label || '');
        altModal.show();
        if (productId || label) fetchAlternatives(productId, label);
        else $('#alt-body').empty();
    }
    $('#btn-open-alt').on('click', function () {
        var item = cart[selectedIdx], q = $('#pos-search').val().trim();
        if (!q && item) openAlternatives(item.productId, item.nameAr); else openAlternatives(null, q);
    });
    $('#btn-alt-search').on('click', function () { fetchAlternatives(null, $('#alt-search-input').val().trim()); });
    $('#alt-search-input').on('keydown', function (e) {
        if (e.key === 'Enter') { e.preventDefault(); fetchAlternatives(null, $(this).val().trim()); }
    });

    // ---------- keyboard ----------
    var keys = {
        F2: function () { $('#pos-search').trigger('focus').trigger('select'); },
        F3: function () { $('#pos-cart-body tr').eq(selectedIdx).find('.pos-qty-input').trigger('focus'); },
        F4: cycleUnit,
        F6: function () { $('#pos-inv-discount').trigger('focus').trigger('select'); },
        F7: function () { customer ? $('#pos-customer-clear').trigger('focus') : $('#pos-customer-search').trigger('focus'); },
        F8: holdCart,
        F9: function () { if (cfg.canReturn) window.location.href = cfg.returnUrl; },
        F10: checkout
    };
    $(document).on('keydown', function (e) {
        if (e.key === 'Escape') { closeResults(); return; }
        if (!keys[e.key] || e.ctrlKey || e.altKey || e.shiftKey) return;
        e.preventDefault();
        if (!e.originalEvent.repeat && !$('.modal.show').length) keys[e.key]();
    });

    // ---------- start ----------
    try { lastSale = JSON.parse(sessionStorage.getItem(cfg.draftKey + '.last') || 'null'); } catch (e) { }
    try { exchange = JSON.parse(sessionStorage.getItem(EXCHANGE_KEY) || 'null'); } catch (e) { }
    var draft = null;
    try { draft = JSON.parse(localStorage.getItem(cfg.draftKey) || 'null'); } catch (e) { }
    if (draft && draft.lines && draft.lines.length) {
        activeHeldId = draft.heldId || null;
        requestId = draft.requestId || requestId;
        restore(draft);
    } else {
        render();
    }
    if (cfg.refillCustomer) {
        // A refresh must not add them twice.
        history.replaceState(null, '', window.location.pathname);
        (cart.length ? holdCart() : $.Deferred().resolve().promise()).done(function () { loadRefill(cfg.refillCustomer); });
    }
});
