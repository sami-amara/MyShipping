using Business.Contracts.Shipment;
using Business.DTOS;
using System.Threading.Tasks;

namespace Business.Services.Shipment.ManageShipmentsState
{
    public class UpdateShipment : IShipmentStateHandler
    {
        private readonly IShipmentCommand _shipment;

        // IShipmentsStatus is kept in the constructor so your DI registration does not change.
        public UpdateShipment(IShipmentCommand shipment, IShipmentsStatus status)
        {
            _shipment = shipment;
        }

        public ShipmentStatusEnum TargetState => ShipmentStatusEnum.Updated;

        // Edit validates the rule, saves the fields, writes the state and the history in ONE transaction.
        public Task HandleState(ShippmentDto shipment) => _shipment.Edit(shipment);
    }
}














//using Business.Contracts.Shipment;
//using Business.DTOS;
//using System;
//using System.Collections.Generic;
//using System.Linq;
//using System.Text;
//using System.Threading.Tasks;

//namespace Business.Services.Shipment.ManageShipmentsState
//{
//    public class UpdateShipment : IShipmentStateHandler
//    {
//        IShipmentCommand _shipment;
//        IShipmentsStatus _status;
//        public UpdateShipment(IShipmentCommand shipment,IShipmentsStatus status)
//        {
//            _shipment = shipment;
//            _status = status;
//        }

//        public ShipmentStatusEnum TargetState { get => ShipmentStatusEnum.Updated; }

//        public async Task HandleState(ShippmentDto shipment)
//        {
//            await _shipment.Edit(shipment);
//            await _shipment.ChangeStatusAsync(shipment.Id, (int)TargetState);
//            await _status.Add(shipment.Id, TargetState);
//        }
//    }
//}
