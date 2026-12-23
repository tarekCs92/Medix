// Shared helpers used by several screens (POS, returns).
window.Medix = (function () {
    // Same results as the server's decimal rounding (half away from zero) despite binary floats.
    function clean(v) { return parseFloat(v.toPrecision(12)); }
    function round2(v) {
        var sign = v < 0 ? -1 : 1;
        return sign * Math.round(clean(Math.abs(v) * 100)) / 100;
    }
    return {
        clean: clean,
        round2: round2,
        money: function (v) { return round2(v || 0).toFixed(2); },
        // 27 (base units) -> "2 علبة + 1 شريط + 2 قرص". units: [{ name, factor }]
        packs: function (qtyBase, units) {
            var left = Math.abs(qtyBase), parts = [];
            (units || []).slice().sort(function (a, b) { return b.factor - a.factor; }).forEach(function (u) {
                var n = Math.floor(left / u.factor);
                if (n > 0) { parts.push(n + ' ' + u.name); left -= n * u.factor; }
            });
            if (left > 0 || !parts.length) parts.push(String(left));
            return (qtyBase < 0 ? '-' : '') + parts.join(' + ');
        },
        // Arabic-Indic digits typed on an Arabic keyboard -> 0-9
        digits: function (s) {
            return String(s || '').replace(/[\u0660-\u0669]/g, function (d) { return d.charCodeAt(0) - 0x0660; });
        },
        newId: function () {
            if (window.crypto && crypto.randomUUID) return crypto.randomUUID();
            // randomUUID needs HTTPS or localhost; cashier PCs reach the branch server over plain LAN HTTP.
            var b = crypto.getRandomValues(new Uint8Array(16));
            b[6] = (b[6] & 0x0f) | 0x40; b[8] = (b[8] & 0x3f) | 0x80;
            var h = Array.from(b, function (x) { return ('0' + x.toString(16)).slice(-2); }).join('');
            return [h.slice(0, 8), h.slice(8, 12), h.slice(12, 16), h.slice(16, 20), h.slice(20)].join('-');
        },
        postJson: function (url, data) {
            return $.ajax({ url: url, method: 'POST', contentType: 'application/json', data: JSON.stringify(data) });
        },
        // navigator.clipboard is missing on plain-HTTP LAN addresses, so copy through a text area.
        copyFrom: function ($btn, text) {
            var rtl = document.documentElement.dir === 'rtl', old = $btn.html();
            var $area = $('<textarea class="position-fixed opacity-0">').val(text).appendTo('body').trigger('select');
            var ok = document.execCommand('copy');
            $area.remove();
            $btn.text(ok ? (rtl ? 'اتنسخ' : 'Copied') : (rtl ? 'تعذر النسخ' : 'Copy failed'));
            setTimeout(function () { $btn.html(old); }, 1800);
        },
        errorOf: function (xhr, fallback) {
            return (xhr.responseJSON && xhr.responseJSON.error) || fallback;
        },
        // A scanned receipt, e.g. B01-S26-000012 (letters may arrive in the Arabic keyboard layout).
        isInvoiceNumber: function (s) { return /^[^\s-]{1,12}-[^\s\d-]{1,2}\d{2}-\d{6}$/.test(s || ''); }
    };
})();

// Shared UI helpers (jQuery). Screen-specific code goes in each view's Scripts section.
$(function () {
    // Send the antiforgery token with every jQuery AJAX POST (MVC endpoints validate it).
    var token = $('input[name="__RequestVerificationToken"]').first().val();
    if (token) {
        $.ajaxSetup({ headers: { 'RequestVerificationToken': token } });
    }

    // Persist user preference for the mini icon-only sidebar (collapsed by default).
    $(document).on('click', '[data-lte-toggle="sidebar"]', function () {
        setTimeout(function () {
            try {
                localStorage.setItem('medix.sidebar', document.body.classList.contains('sidebar-collapse') ? 'collapsed' : 'open');
            } catch (e) { }
        }, 0);
    });

    // Edge mode: live header sync status pill (local polling, zero CDN).
    var $syncPill = $('#medix-sync-pill');
    if ($syncPill.length) {
        var statusUrl = $syncPill.data('status-url');
        var isRtl = document.documentElement.dir === 'rtl';
        function refreshSyncPill() {
            $.getJSON(statusUrl).done(function (s) {
                var $dot = $('#medix-sync-dot');
                var $label = $('#medix-sync-label');
                var $badge = $('#medix-sync-badge');
                var $time = $('#medix-sync-time');
                $dot.removeClass('bg-secondary bg-success bg-warning bg-danger');
                if (s.rejectedOutboxCount > 0) {
                    $dot.addClass('bg-danger');
                    $label.text(isRtl ? 'خطأ مزامنة' : 'Sync Error');
                } else if (s.isOnline) {
                    $dot.addClass('bg-success');
                    $label.text(isRtl ? 'أونلاين' : 'Online');
                } else {
                    $dot.addClass('bg-warning');
                    $label.text(isRtl ? 'أوفلاين' : 'Offline');
                }
                if (s.pendingOutboxCount > 0 || s.rejectedOutboxCount > 0) {
                    $badge.text(s.pendingOutboxCount + s.rejectedOutboxCount)
                        .toggleClass('bg-danger text-white', s.rejectedOutboxCount > 0)
                        .toggleClass('bg-warning text-dark', s.rejectedOutboxCount === 0)
                        .removeClass('d-none');
                } else {
                    $badge.addClass('d-none');
                }
                var ts = s.lastPushAt || s.lastHeartbeatAt;
                if (ts) {
                    var dt = new Date(ts);
                    $time.text(dt.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' }));
                }
            });
        }
        refreshSyncPill();
        setInterval(refreshSyncPill, 15000);
    }
});
