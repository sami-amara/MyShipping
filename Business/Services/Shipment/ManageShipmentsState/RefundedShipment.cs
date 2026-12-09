using Business.Contracts;
using Business.Contracts.Exceptions;
using Business.Contracts.Shipment;
using Business.DTOS;
using Business.Rules;
using System.Threading.Tasks;

namespace Business.Services.Shipment.ManageShipmentsState
{
    public class RefundedShipment : IShipmentStateHandler
    {
        private readonly IShipmentCommand _shipment;
        private readonly IShipmentsStatus _status;
        private readonly IShipmentQuery _shipmentQuery;
        private readonly ICurrentUser _currentUser;

        public RefundedShipment(IShipmentCommand shipment, IShipmentsStatus status,
            IShipmentQuery shipmentQuery, ICurrentUser currentUser)
        {
            _shipment = shipment;
            _status = status;
            _shipmentQuery = shipmentQuery;
            _currentUser = currentUser;
        }

        public ShipmentStatusEnum TargetState => ShipmentStatusEnum.Refunded;

        public async Task HandleState(ShippmentDto shipment)
        {
            var current = await _shipmentQuery.GetByIdAsync(shipment.Id)
                ?? throw new BusinessRuleException("Shipment not found.");

            var ruleError = ShipmentPaymentRules.ValidateCanRefund(current.IsPaid, current.CurrentState);
            if (ruleError != null)
                throw new BusinessRuleException(ruleError);

            var reason = shipment.RefundReason ?? "Refunded only";

            await _shipment.Refunded(shipment.Id, _currentUser.GetLoggedInUser(), reason);
            await _status.Add(shipment.Id, TargetState);
        }
    }
}



















//using Business.Contracts;
//using Business.Contracts.Exceptions;
//using Business.Contracts.Shipment;
//using Business.DTOS;
//using Business.Rules;

//namespace Business.Services.Shipment.ManageShipmentsState
//{
//    public class RefundedShipment : IShipmentStateHandler
//    {
//        private readonly IShipmentCommand _shipment;
//        private readonly IShipmentsStatus _status;
//        private readonly IShipmentQuery _shipmentQuery;
//        private readonly IUserService _userService;

//        public RefundedShipment(
//            IShipmentCommand shipment,
//            IShipmentsStatus status,
//            IShipmentQuery shipmentQuery,
//            IUserService userService)
//        {
//            _shipment = shipment;
//            _status = status;
//            _shipmentQuery = shipmentQuery;
//            _userService = userService;
//        }

//        public ShipmentStatusEnum TargetState => ShipmentStatusEnum.Refunded;

//        public async Task HandleState(ShippmentDto shipment)
//        {
//            var currentShipment = await _shipmentQuery.GetByIdAsync(shipment.Id);
//            if (currentShipment == null)
//                throw new BusinessRuleException("Shipment not found.");

//            var ruleError = ShipmentPaymentRules.ValidateCanRefund(
//                currentShipment.IsPaid, currentShipment.CurrentState);
//            if (ruleError != null)
//                throw new BusinessRuleException(ruleError);



//            var userId = _userService.GetLoggedInUser();
//            var reason = shipment.RefundReason ?? "Refunded only";

//            await _shipment.Refunded(shipment.Id, userId, reason);
//            await _shipment.ChangeStatusAsync(shipment.Id, (int)TargetState);
//            await _status.Add(shipment.Id, TargetState);
//        }
//    }
//}





















