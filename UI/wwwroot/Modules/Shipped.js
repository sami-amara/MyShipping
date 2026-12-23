/*
 * Shipped page: marks one shipment as shipped.
 * Only the shipment id is sent; the server checks the shipment and your role.
 */
(function () {
    'use strict';

    function showError(message) {
        if (window.showAlert && typeof showAlert.Error === 'function') {
            showAlert.Error('Error', message);
        } else {
            alert(message);
        }
    }

    function init() {
        var button = document.getElementById('btnMarkShipped');
        var idField = document.getElementById('shipmentId');
        if (!button || !idField) {
            return;
        }

        button.addEventListener('click', async function () {
            if (typeof ShipmentApiClient === 'undefined') {
                showError('Shipment service not available');
                return;
            }

            button.disabled = true;
            try {
                await ShipmentApiClient.shipped(idField.value);
                window.location.href = '/admin/Shipments/List?shipped=1&shippedId=' + encodeURIComponent(idField.value);
            } catch (err) {
                button.disabled = false;
                showError((err && (err.message || (err.responseJSON && err.responseJSON.message))) || 'Failed to mark as shipped.');
            }
        });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();

















// /* eslint-disable no-undef */

// // Shipped.js: Handles Mark Shipped functionality
// (function () {
//     'use strict';

//     $(document).ready(function () {
//         const btn = document.querySelector('#btnMarkShipped');
//         if (!btn) return;

//         btn.addEventListener('click', function () {
//             const idInput = document.querySelector('input[name="Id"]');
//             const id = idInput?.value;

//             if (!id) {
//                 if (window.showAlert && typeof showAlert.Error === 'function') {
//                     showAlert.Error('Error', 'Missing shipment ID');
//                 } else {
//                     alert('Missing shipment ID');
//                 }
//                 return;
//             }

//             if (window.ShipmentService && typeof ShipmentService.shippedShipment === 'function') {
//                 ShipmentService.shippedShipment(id, {
//                     button: btn,
//                     redirect: true,
//                     redirectUrl: '/admin/Shipments/List?shipped=1&shippedId=' + encodeURIComponent(id)
//                 }).catch(err => {
//                     if (err && err.mapped) return;
//                     const msg = (err && (err.message || err.responseJSON?.message)) || 'Failed to mark as shipped';
//                     if (window.showAlert && typeof showAlert.Error === 'function') {
//                         showAlert.Error('Error', msg);
//                     }
//                 });
//             } else {
//                 console.error('ShipmentService.shippedShipment not available');
//                 if (window.showAlert && typeof showAlert.Error === 'function') {
//                     showAlert.Error('Error', 'Shipment service not available');
//                 }
//             }
//         });
//     });
// })();
