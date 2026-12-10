using Business.Contracts;
using Business.Contracts.Exceptions;
using Business.Contracts.Shipment;
using Business.DTOS;
using Business.Rules;
using System;
using System.Threading.Tasks;

namespace Business.Services.Shipment.ManageShipmentsState
{
    public class ReadyForShippingShipment : IShipmentStateHandler
    {
        private readonly IShipmentCommand _shipment;
        private readonly IShipmentsStatus _status;
        private readonly IShipmentQuery _shipmentQuery;
        private readonly ICurrentUser _currentUser;

        public ReadyForShippingShipment(IShipmentCommand shipment, IShipmentsStatus status,
            IShipmentQuery shipmentQuery, ICurrentUser currentUser)
        {
            _shipment = shipment;
            _status = status;
            _shipmentQuery = shipmentQuery;
            _currentUser = currentUser;
        }

        public ShipmentStatusEnum TargetState => ShipmentStatusEnum.ReadyForShipping;

        public async Task HandleState(ShippmentDto shipment)
        {
            if (shipment == null || shipment.Id == Guid.Empty)
                throw new BusinessRuleException("Shipment ID is required.");

            var current = await _shipmentQuery.GetByIdAsync(shipment.Id)
                ?? throw new BusinessRuleException("Shipment not found.");

            var ruleError = ShipmentWorkflowRules.ValidateCanMarkReady(current.IsPaid, current.CurrentState);
            if (ruleError != null)
                throw new BusinessRuleException(ruleError);

            // Carrier: taken from the request, or the one already saved on the shipment.
            // This part stays here because it needs the request DTO, which the rules class does not see.
            var carrierId = (shipment.CarrierId.HasValue && shipment.CarrierId.Value != Guid.Empty)
                ? shipment.CarrierId.Value
                : current.CarrierId;

            if (!carrierId.HasValue || carrierId.Value == Guid.Empty)
                throw new BusinessRuleException("A carrier must be selected before marking the shipment ready for shipping.");

            await _shipment.ReadyForShip(shipment.Id, carrierId.Value, _currentUser.GetLoggedInUser());
            await _status.Add(shipment.Id, TargetState);
        }
    }
}



