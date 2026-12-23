/*
 * Payment transaction details.
 * Clears the refund reason when the refund popup is closed.
 */
(function () {
    function init() {
        var modal = document.getElementById('refundModal');
        if (!modal) {
            return;
        }

        modal.addEventListener('hidden.bs.modal', function () {
            var reason = document.getElementById('reason');
            if (reason) {
                reason.value = '';
            }
        });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();



















