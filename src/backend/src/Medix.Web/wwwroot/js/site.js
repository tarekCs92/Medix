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
});
