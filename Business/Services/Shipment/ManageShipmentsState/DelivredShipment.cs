using Business.Contracts;
using Business.Contracts.Exceptions;
using Business.Contracts.Shipment;
using Business.DTOS;
using Business.Rules;
using System.Threading.Tasks;

namespace Business.Services.Shipment.ManageShipmentsState
{
    public class DelivredShipment : IShipmentStateHandler
    {
        private readonly IShipmentCommand _shipment;
        private readonly IShipmentsStatus _status;
        private readonly IShipmentQuery _shipmentQuery;
        private readonly ICurrentUser _currentUser;

        public DelivredShipment(IShipmentCommand shipment, IShipmentsStatus status,
            IShipmentQuery shipmentQuery, ICurrentUser currentUser)
        {
            _shipment = shipment;
            _status = status;
            _shipmentQuery = shipmentQuery;
            _currentUser = currentUser;
        }

        public ShipmentStatusEnum TargetState => ShipmentStatusEnum.Delivered;

        public async Task HandleState(ShippmentDto shipment)
        {
            var current = await _shipmentQuery.GetByIdAsync(shipment.Id)
                ?? throw new BusinessRuleException("Shipment not found.");

            var ruleError = ShipmentWorkflowRules.ValidateCanDeliver(current.IsPaid, current.CurrentState);
            if (ruleError != null)
                throw new BusinessRuleException(ruleError);

            await _shipment.Delivered(shipment.Id, _currentUser.GetLoggedInUser());
            await _status.Add(shipment.Id, TargetState);
        }
    }
}







