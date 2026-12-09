using Business.Contracts;
using Business.Contracts.Exceptions;
using Business.Contracts.Shipment;
using Business.DTOS;
using Business.Rules;
using System;
using System.Threading.Tasks;

namespace Business.Services.Shipment.ManageShipmentsState
{
    public class ReturnedShipment : IShipmentStateHandler
    {
        private readonly IShipmentCommand _shipment;
        private readonly IShipmentsStatus _status;
        private readonly IShipmentQuery _shipmentQuery;
        private readonly ICurrentUser _currentUser;

        public ReturnedShipment(
            IShipmentCommand shipment,
            IShipmentsStatus status,
            IShipmentQuery shipmentQuery,
            ICurrentUser currentUser)
        {
            _shipment = shipment;
            _status = status;
            _shipmentQuery = shipmentQuery;
            _currentUser = currentUser;
        }

        public ShipmentStatusEnum TargetState => ShipmentStatusEnum.Returned;

        public async Task HandleState(ShippmentDto shipment)
        {
            if (shipment == null || shipment.Id == Guid.Empty)
                throw new ArgumentException("Shipment ID is required for return");

            // 1. Validate shipment exists
            var currentShipment = await _shipmentQuery.GetByIdAsync(shipment.Id);
            if (currentShipment == null)
                throw new BusinessRuleException("Shipment not found.");

            // 2. Business rule: only shipments that were physically out (Shipped or Delivered)
            var ruleError = ShipmentPaymentRules.ValidateCanReturn(currentShipment.CurrentState);
            if (ruleError != null)
                throw new BusinessRuleException(ruleError);

            // 3. Record audit fields (ReturnedBy, ReturnedAt, ReturnReason)
            var userId = _currentUser.GetLoggedInUser();
            var reason = shipment.ReturnReason ?? "Package returned to warehouse";
            await _shipment.Returned(shipment.Id, userId, reason);

            // 4. Status history
            await _status.Add(shipment.Id, TargetState);
        }
    }
}











