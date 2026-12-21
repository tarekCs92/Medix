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
