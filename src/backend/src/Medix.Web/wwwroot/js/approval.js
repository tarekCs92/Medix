// Manager approval on the cashier's screen: the server refused, a manager picks their name and types their PIN,
// and the same request is sent again with the approval. The PIN is never kept.
(function (M) {
    var CODES = ['sales.price_override_forbidden', 'sales.discount_forbidden', 'sales.discount_limit_exceeded',
        'sales.return_no_invoice_forbidden', 'sales.return_policy'];
    var LAST_KEY = 'medix.approval.last';

    M.needsApproval = function (xhr) {
        var code = (xhr.responseJSON && xhr.responseJSON.code) || '';
        return CODES.indexOf(code) >= 0 || code.indexOf('approval.') === 0;
    };

    /** approvers: [{ id, fullName }]. Resolves with { approverId, pin }, rejects when the dialog is closed. */
    M.askApproval = function (approvers, message) {
        var result = $.Deferred(), approval = null;
        var rtl = document.documentElement.dir === 'rtl';
        function t(ar, en) { return rtl ? ar : en; }

        var $who = $('<select class="form-select mb-2" id="approval-who">');
        approvers.forEach(function (a) { $who.append($('<option>').val(a.id).text(a.fullName)); });
        var last = null;
        try { last = localStorage.getItem(LAST_KEY); } catch (e) { }
        if (approvers.some(function (a) { return a.id === last; })) $who.val(last);
        var $pin = $('<input type="password" inputmode="numeric" autocomplete="off" maxlength="6" autofocus class="form-control form-control-lg text-center" dir="ltr" id="approval-pin">');

        var $form = $('<form class="modal-content">').append(
            $('<div class="modal-header py-2">').append(
                $('<h6 class="modal-title fw-bold">').append('<i class="bi bi-shield-lock text-primary me-1"></i>', document.createTextNode(t('موافقة المدير', 'Manager approval'))),
                $('<button type="button" class="btn-close" data-bs-dismiss="modal">').attr('aria-label', t('إغلاق', 'Close'))),
            $('<div class="modal-body">').append(
                $('<div class="alert alert-warning py-2 small">').text(message),
                $('<label class="form-label small fw-semibold" for="approval-who">').text(t('مين بيوافق؟', 'Who approves?')), $who,
                $('<label class="form-label small fw-semibold" for="approval-pin">').text(t('رقم الـ PIN', 'PIN')), $pin),
            $('<div class="modal-footer py-2">').append(
                $('<button type="submit" class="btn btn-primary fw-semibold w-100">').text(t('موافق', 'Approve'))));
        var $modal = $('<div class="modal fade" tabindex="-1">').append($('<div class="modal-dialog modal-dialog-centered modal-sm">').append($form)).appendTo('body');
        var modal = new bootstrap.Modal($modal[0]);

        $form.on('submit', function (e) {
            e.preventDefault();
            var pin = M.digits($pin.val()).trim();
            if (!/^\d{4,6}$/.test(pin)) { $pin.addClass('is-invalid').trigger('focus').trigger('select'); return; }
            try { localStorage.setItem(LAST_KEY, $who.val()); } catch (err) { }
            approval = { approverId: $who.val(), pin: pin };
            modal.hide();
        });
        $modal.on('hidden.bs.modal', function () {
            modal.dispose();
            $modal.remove();
            if (approval) result.resolve(approval); else result.reject();
        });
        modal.show();
        return result.promise();
    };
})(window.Medix);
