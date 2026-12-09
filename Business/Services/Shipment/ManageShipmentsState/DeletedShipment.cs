using Business.Contracts;
using Business.Contracts.Exceptions;
using Business.Contracts.Shipment;
using Business.DTOS;
using Business.Rules;
using System.Threading.Tasks;

namespace Business.Services.Shipment.ManageShipmentsState
{
    public class DeletedShipment : IShipmentStateHandler
    {
        private readonly IShipmentCommand _shipment;
        private readonly IShipmentsStatus _status;
        private readonly IShipmentQuery _shipmentQuery;
        private readonly ICurrentUser _currentUser;

        public DeletedShipment(IShipmentCommand shipment, IShipmentsStatus status,
            IShipmentQuery shipmentQuery, ICurrentUser currentUser)
        {
            _shipment = shipment;
            _status = status;
            _shipmentQuery = shipmentQuery;
            _currentUser = currentUser;
        }

        public ShipmentStatusEnum TargetState => ShipmentStatusEnum.Deleted;

        public async Task HandleState(ShippmentDto shipment)
        {
            var current = await _shipmentQuery.GetByIdAsync(shipment.Id)
                ?? throw new BusinessRuleException("Shipment not found.");

            var ruleError = ShipmentPaymentRules.ValidateCanDelete(current.IsPaid, current.CurrentState);
            if (ruleError != null)
                throw new BusinessRuleException(ruleError);

            // Delete() also checks ownership (owner or admin) and writes DeletedBy/DeletedDate.
            await _shipment.Delete(shipment.Id, _currentUser.GetLoggedInUser());
            await _status.Add(shipment.Id, TargetState);
        }
    }
}














//using Business.Contracts;
//using Business.Contracts.Exceptions;
//using Business.Contracts.Shipment;
//using Business.DTOS;
//using Business.Rules;
//using DataAccessLayer.Contracts;
//using Domains;
//using System;
//using System.Collections.Generic;
//using System.Linq;
//using System.Text;
//using System.Threading.Tasks;

//namespace Business.Services.Shipment.ManageShipmentsState
//{
//    public class DeletedShipment : IShipmentStateHandler
//    {
//        private readonly IShipmentCommand _shipment;

//        IShipmentQuery _shipmentQuery;
//        private readonly IShipmentsStatus _status;
//        private readonly IGenericRepository<TbShippment> _repo;
//        private readonly IUserService _userService;

//        public DeletedShipment(
//            IShipmentCommand shipment, 
//            IShipmentsStatus status,
//            IGenericRepository<TbShippment> repo,
//            IUserService userService,
//            IShipmentQuery shipmentQuery)
//        {
//            _shipment = shipment;
//            _status = status;
//            _repo = repo;
//            _userService = userService;
//            _shipmentQuery = shipmentQuery;
//        }

//        public ShipmentStatusEnum TargetState { get => ShipmentStatusEnum.Deleted; }
//        public async Task HandleState(ShippmentDto shipment)
//        {
//            // 1. Validate shipment exists
//            var currentShipment = await _shipmentQuery.GetByIdAsync(shipment.Id);
//            if (currentShipment == null)
//                throw new BusinessRuleException("Shipment not found.");

//            // 2. Business rules (unpaid and still Created), shared with the UI buttons
//            var ruleError = ShipmentPaymentRules.ValidateCanDelete(currentShipment.IsPaid, currentShipment.CurrentState);
//            if (ruleError != null)
//                throw new BusinessRuleException(ruleError);

//            // 3. Get the logged-in user and execute soft delete
//            var userId = _userService.GetLoggedInUser();
//            await _shipment.Delete(shipment.Id, userId);

//            // 4. Update status & history
//            await _shipment.ChangeStatusAsync(shipment.Id, (int)TargetState);
//            await _status.Add(shipment.Id, TargetState);
//        }

//    }
//}
