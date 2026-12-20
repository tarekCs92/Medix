// Shared UI helpers (jQuery). Screen-specific code goes in each view's Scripts section.
$(function () {
    // Send the antiforgery token with every jQuery AJAX POST (MVC endpoints validate it).
    var token = $('input[name="__RequestVerificationToken"]').first().val();
    if (token) {
        $.ajaxSetup({ headers: { 'RequestVerificationToken': token } });
    }
});
