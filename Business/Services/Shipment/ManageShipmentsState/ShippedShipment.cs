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















//using Business.Contracts;
//using Business.Contracts.Exceptions;
//using Business.Contracts.Shipment;
//using Business.DTOS;
//using System;
//using System.Collections.Generic;
//using System.Linq;
//using System.Text;
//using System.Threading.Tasks;

//namespace Business.Services.Shipment.ManageShipmentsState
//{
//    public class ShippedShipment : IShipmentStateHandler
//    {
//        IShipmentCommand _shipment;
//        IShipmentsStatus _status;
//        IUserService _userService;
//        IShipmentQuery _shipmentQuery;

//        public ShippedShipment(IShipmentCommand shipment, IShipmentsStatus status,
//            IUserService IUserService, IShipmentQuery shipmentQuery)
//        {
//            _shipment = shipment;
//            _status = status;
//            _userService = IUserService;
//            _shipmentQuery = shipmentQuery;
//        }

//        public ShipmentStatusEnum TargetState { get => ShipmentStatusEnum.Shipped; }

//        public async Task HandleState(ShippmentDto shipment)
//        {
//            // ? PAYMENT VALIDATION: Shipment MUST be paid before shipping
//            // Load current shipment from database to get accurate IsPaid status
//            var currentShipment = await _shipmentQuery.GetByIdAsync(shipment.Id);
//            if (currentShipment == null)
//                throw new BusinessRuleException("Shipment not found.");
//            if (!currentShipment.IsPaid)
//            {
//                throw new BusinessRuleException("Shipment must be paid before it can be shipped.");
//            }

//            var userId = _userService.GetLoggedInUser();

//            await _shipment.Shipped(shipment.Id, userId);
//            await _shipment.ChangeStatusAsync(shipment.Id, (int)TargetState);
//            await _status.Add(shipment.Id, TargetState);
//        }
//    }
//}
