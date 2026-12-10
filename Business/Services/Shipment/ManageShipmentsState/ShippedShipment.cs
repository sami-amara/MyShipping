using Business.Contracts;
using Business.Contracts.Exceptions;
using Business.Contracts.Shipment;
using Business.DTOS;
using Business.Rules;
using System.Threading.Tasks;

namespace Business.Services.Shipment.ManageShipmentsState
{
    public class ShippedShipment : IShipmentStateHandler
    {
        private readonly IShipmentCommand _shipment;
        private readonly IShipmentsStatus _status;
        private readonly IShipmentQuery _shipmentQuery;
        private readonly ICurrentUser _currentUser;

        public ShippedShipment(IShipmentCommand shipment, IShipmentsStatus status,
            IShipmentQuery shipmentQuery, ICurrentUser currentUser)
        {
            _shipment = shipment;
            _status = status;
            _shipmentQuery = shipmentQuery;
            _currentUser = currentUser;
        }

        public ShipmentStatusEnum TargetState => ShipmentStatusEnum.Shipped;

        public async Task HandleState(ShippmentDto shipment)
        {
            var current = await _shipmentQuery.GetByIdAsync(shipment.Id)
                ?? throw new BusinessRuleException("Shipment not found.");

            var ruleError = ShipmentWorkflowRules.ValidateCanShip(current.IsPaid, current.CurrentState);
            if (ruleError != null)
                throw new BusinessRuleException(ruleError);

            await _shipment.Shipped(shipment.Id, _currentUser.GetLoggedInUser());
            await _status.Add(shipment.Id, TargetState);
        }
    }
}














