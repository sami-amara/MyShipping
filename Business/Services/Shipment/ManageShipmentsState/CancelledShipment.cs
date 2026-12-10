
using Business.Contracts;
using Business.Contracts.Exceptions;
using Business.Contracts.Payments;
using Business.Contracts.Shipment;
using Business.DTOS;
using Business.Rules;
using Microsoft.Extensions.Logging;
using System;
using System.Threading.Tasks;

namespace Business.Services.Shipment.ManageShipmentsState
{
    public class CancelledShipment : IShipmentStateHandler
    {
        private readonly IShipmentCommand _shipment;
        private readonly IShipmentsStatus _status;
        private readonly IShipmentQuery _shipmentQuery;
        private readonly ICurrentUser _currentUser;
        private readonly IPaymentTransactionService _paymentTransactionService;
        private readonly ILogger<CancelledShipment> _logger;

        public CancelledShipment(
            IShipmentCommand shipment,
            IShipmentsStatus status,
            IShipmentQuery shipmentQuery,
            ICurrentUser currentUser,
            IPaymentTransactionService paymentTransactionService,
            ILogger<CancelledShipment> logger)
        {
            _shipment = shipment;
            _status = status;
            _shipmentQuery = shipmentQuery;
            _currentUser = currentUser;
            _paymentTransactionService = paymentTransactionService;
            _logger = logger;
        }

        public ShipmentStatusEnum TargetState => ShipmentStatusEnum.Cancelled;

        public async Task HandleState(ShippmentDto shipment)
        {
            if (shipment == null || shipment.Id == Guid.Empty)
                throw new BusinessRuleException("Shipment ID is required.");

            var current = await _shipmentQuery.GetByIdAsync(shipment.Id)
                ?? throw new BusinessRuleException("Shipment not found.");

            // Every rule is checked BEFORE any money moves.
            var ruleError = ShipmentPaymentRules.ValidateCanCancel(current.CurrentState);
            if (ruleError != null)
                throw new BusinessRuleException(ruleError);

            var reason = shipment.CancellationReason ?? "Shipment cancelled by user/admin";
            var userId = _currentUser.GetLoggedInUser();

            if (current.IsPaid)
            {
                // Safe to retry: if an earlier attempt already refunded the money but failed afterwards,
                // do not refund a second time. Just finish the cancellation.
                if (await _paymentTransactionService.IsRefundedAsync(shipment.Id))
                {
                    _logger.LogWarning(
                        "Cancel retry for shipment {ShipmentId}: the payment was already refunded, skipping the refund.",
                        shipment.Id);
                }
                else
                {
                    await _paymentTransactionService.RefundPayment(shipment.Id, reason);
                }
            }

            try
            {
                //throw new InvalidOperationException("TEST: simulate DB failure");
                await _shipment.Cancelled(shipment.Id, userId, reason);
                await _status.Add(shipment.Id, TargetState);
            }
            catch (Exception ex)
            {
                if (current.IsPaid)
                {
                    _logger.LogCritical(ex,
                        "CANCEL_STATE_MISMATCH: the payment for shipment {ShipmentId} was refunded but the shipment " +
                        "could not be marked as Cancelled. Press Cancel again: it skips the refund and finishes the cancellation.",
                        shipment.Id);
                }
                throw;
            }
        }
    }
}



















//using Business.Contracts;
//using Business.Contracts.Exceptions;
//using Business.Contracts.Payments;
//using Business.Contracts.Shipment;
//using Business.DTOS;
//using Business.Rules;
//using System;
//using System.Threading.Tasks;

//namespace Business.Services.Shipment.ManageShipmentsState
//{
//    public class CancelledShipment : IShipmentStateHandler
//    {
//        private readonly IShipmentCommand _shipment;
//        private readonly IShipmentsStatus _status;
//        private readonly IShipmentQuery _shipmentQuery;
//        private readonly ICurrentUser _currentUser;
//        private readonly IPaymentTransactionService _paymentTransactionService;

//        public CancelledShipment(
//            IShipmentCommand shipment,
//            IShipmentsStatus status,
//            IShipmentQuery shipmentQuery,
//            ICurrentUser currentUser,
//            IPaymentTransactionService paymentTransactionService)
//        {
//            _shipment = shipment;
//            _status = status;
//            _shipmentQuery = shipmentQuery;
//            _currentUser = currentUser;
//            _paymentTransactionService = paymentTransactionService;
//        }

//        public ShipmentStatusEnum TargetState => ShipmentStatusEnum.Cancelled;

//        public async Task HandleState(ShippmentDto shipment)
//        {
//            if (shipment == null || shipment.Id == Guid.Empty)
//                throw new ArgumentException("Shipment ID is required for cancellation");

//            // 1. Validate shipment exists
//            var currentShipment = await _shipmentQuery.GetByIdAsync(shipment.Id);
//            if (currentShipment == null)
//                throw new BusinessRuleException("Shipment not found.");

//            // 2. Business rule, checked BEFORE any money moves (same principle as the refund fix)
//            var ruleError = ShipmentPaymentRules.ValidateCanCancel(currentShipment.CurrentState);
//            if (ruleError != null)
//                throw new BusinessRuleException(ruleError);

//            // 3. If it was paid, automatically refund the payment through the gateway
//            var reason = shipment.CancellationReason ?? "Shipment cancelled by user/admin";
//            if (currentShipment.IsPaid)
//            {
//                await _paymentTransactionService.RefundPayment(shipment.Id, reason);
//            }

//            // 4. Update shipment audit fields (CancelledBy, CancelledAt, CancellationReason) and IsPaid
//            var userId = _currentUser.GetLoggedInUser();
//            await _shipment.Cancelled(shipment.Id, userId, reason);

//            // 5. Status history
//            await _status.Add(shipment.Id, TargetState);
//        }
//    }
//}











