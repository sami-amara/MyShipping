using Business.Contracts;
using Business.Contracts.Exceptions;
using Business.Contracts.Payments;
using Business.Contracts.Shipment;
using Business.DTOS;
using Business.Rules;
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

        public CancelledShipment(
            IShipmentCommand shipment,
            IShipmentsStatus status,
            IShipmentQuery shipmentQuery,
            ICurrentUser currentUser,
            IPaymentTransactionService paymentTransactionService)
        {
            _shipment = shipment;
            _status = status;
            _shipmentQuery = shipmentQuery;
            _currentUser = currentUser;
            _paymentTransactionService = paymentTransactionService;
        }

        public ShipmentStatusEnum TargetState => ShipmentStatusEnum.Cancelled;

        public async Task HandleState(ShippmentDto shipment)
        {
            if (shipment == null || shipment.Id == Guid.Empty)
                throw new ArgumentException("Shipment ID is required for cancellation");

            // 1. Validate shipment exists
            var currentShipment = await _shipmentQuery.GetByIdAsync(shipment.Id);
            if (currentShipment == null)
                throw new BusinessRuleException("Shipment not found.");

            // 2. Business rule, checked BEFORE any money moves (same principle as the refund fix)
            var ruleError = ShipmentPaymentRules.ValidateCanCancel(currentShipment.CurrentState);
            if (ruleError != null)
                throw new BusinessRuleException(ruleError);

            // 3. If it was paid, automatically refund the payment through the gateway
            var reason = shipment.CancellationReason ?? "Shipment cancelled by user/admin";
            if (currentShipment.IsPaid)
            {
                await _paymentTransactionService.RefundPayment(shipment.Id, reason);
            }

            // 4. Update shipment audit fields (CancelledBy, CancelledAt, CancellationReason) and IsPaid
            var userId = _currentUser.GetLoggedInUser();
            await _shipment.Cancelled(shipment.Id, userId, reason);

            // 5. Status history
            await _status.Add(shipment.Id, TargetState);
        }
    }
}











