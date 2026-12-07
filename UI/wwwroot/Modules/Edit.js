
/* eslint-disable no-undef */
// Edit.ChangeStatus.js: Handles Edit/Update via the generic ChangeStatus endpoint (full DTO)
(function () {
    'use strict';
    $(document).ready(function () {
        const formSelector = '#createShipmentForm';
        const validationRules = window.ShipmentValidationRules;

        const localizedValidation = window.ShipmentValidationTexts || {};
        Object.keys(localizedValidation).forEach(function (fieldName) {
            if (validationRules && validationRules[fieldName]) {
                validationRules[fieldName].requiredMessage = localizedValidation[fieldName];
            }
        });

        // Remove any previously attached handlers
        try {
            if (window.jQuery) {
                $(formSelector).off('submit');
                $(formSelector + ' .next').off('click');
                $(formSelector + ' .previous').off('click');
                // $(formSelector + ' input[name="btnPost"], button[name="btnPost"]').off('click');
                $(formSelector + ' #btnSave, ' + formSelector + ' button[name="command"], ' + formSelector + ' input[name="btnPost"], ' + formSelector + ' button[name="btnPost"]').off('click');
            }
        } catch (e) { /* ignore */ }

        // Attach validation
        try {
            if (window.FormValidator) {
                FormValidator.attach(formSelector, validationRules);
                FormValidator.enableStepValidation(formSelector, validationRules);
            }
        } catch (e) {
            console.warn('Edit.ChangeStatus.js: FormValidator attach failed', e);
        }

        // Load shipment data into the form if available
        if (window.ShipmentService && typeof ShipmentService.loadShipmentData === 'function' && window.ShipmentData) {
            ShipmentService.loadShipmentData(window.ShipmentData);
        }

       
        // Active flow: bind Save click directly (similar to ChangeStatus.js pattern)
        $(formSelector + ' #btnSave, ' + formSelector + ' button[name="command"]').on('click', function (e) {
            e.preventDefault();

            const form = document.querySelector(formSelector);
            if (!form) return;
            if (form._submitting) return;
            form._submitting = true;

            const btn = this;
            try { btn.disabled = true; } catch (x) { }

            const cleanup = function () {
                form._submitting = false;
                try { btn.disabled = false; } catch (x) { }
            };

            const id = form.querySelector('[name="Id"]')?.value;
            const updatedState = (typeof Business !== 'undefined' && Business.Services?.Shipment?.ShipmentStatusEnum?.Updated)
                ? Business.Services.Shipment.ShipmentStatusEnum.Updated : 2;

            if (window.ShipmentService && typeof ShipmentService.adminActions === 'function') {
                ShipmentService.adminActions(id, {
                    action: 'changeStatus',
                    targetState: updatedState,
                    button: btn,
                    redirect: true,
                    redirectUrl: '/Shipments/List?updated=1&updatedId=' + encodeURIComponent(id)
                }).then(function () {
                    cleanup();
                }).catch(function (err) {
                    cleanup();
                    const message = err && (err.message || err.responseJSON?.message || err.responseJSON?.Message) || 'Failed to update shipment.';
                    if (window.showAlert && typeof showAlert.Error === 'function') showAlert.Error('Error', message);
                    else alert(message);
                });
                return;
            }

            // Fallback: bypass other submit handlers and post to MVC action directly
            try {
                HTMLFormElement.prototype.submit.call(form);
            } finally {
                cleanup();
            }
        });
    });
})();


