
using Business.DTOS;
using Business.Services.Shipment.ManageShipmentsState;

namespace Business.Rules
{
    /// <summary>
    /// Single source of truth for which shipment states allow paying, refunding and editing.
    /// Each method returns an error message, or null when the action is allowed.
    /// </summary>
    public static class ShipmentPaymentRules
    {
        public static string? ValidateCanPay(bool isPaid, int state)
        {
            if (isPaid)
                return "This shipment is already paid";

            if (state != (int)ShipmentStatusEnum.Created && state != (int)ShipmentStatusEnum.Updated)
                return "This shipment can no longer be paid";

            return null;
        }
        /// <summary>
        /// Only a brand-new, unpaid shipment can be deleted. A paid one must be cancelled or refunded,
        /// otherwise the money would stay in Stripe with no shipment behind it.
        /// </summary>
        public static string? ValidateCanDelete(bool isPaid, int state)
        {
            if (isPaid)
                return "Paid shipments cannot be deleted. Please cancel or refund the shipment instead.";

            if (state != (int)ShipmentStatusEnum.Created && state != (int)ShipmentStatusEnum.Updated)
             
                return "Only newly created or edited shipments can be deleted.";
            return null;
        }
        /// <summary>
        /// A shipment can be cancelled until it ships. If it was paid, the handler refunds it automatically.
        /// </summary>
        public static string? ValidateCanCancel(int state)
        {
            if (state == (int)ShipmentStatusEnum.Cancelled)
                return "This shipment is already cancelled";

            if (state == (int)ShipmentStatusEnum.Refunded)
                return "This shipment was refunded, so it is already closed";

            if (state is (int)ShipmentStatusEnum.Shipped
                or (int)ShipmentStatusEnum.Delivered
                or (int)ShipmentStatusEnum.Returned
                or (int)ShipmentStatusEnum.Deleted)
                return "Shipments that are already shipped, delivered, or closed cannot be cancelled.";

            return null;
        }
        //public static string? ValidateCanRefund(bool isPaid, int state)
        //{
        //    if (state == (int)ShipmentStatusEnum.Refunded)
        //        return "This shipment was already refunded";

        //    if (!isPaid)
        //        return "Only paid shipments can be refunded";

        //    if (state is (int)ShipmentStatusEnum.Shipped
        //        or (int)ShipmentStatusEnum.Delivered
        //        or (int)ShipmentStatusEnum.Cancelled
        //        or (int)ShipmentStatusEnum.Returned
        //        or (int)ShipmentStatusEnum.Deleted)
        //        return "Shipments that are shipped, delivered, or already closed cannot be refunded";

        //    return null;
        //}
        public static string? ValidateCanRefund(bool isPaid, int state)
        {
            if (state == (int)ShipmentStatusEnum.Refunded)
                return "This shipment was already refunded";

            if (!isPaid)
                return "Only paid shipments can be refunded";

            if (state is (int)ShipmentStatusEnum.Shipped or (int)ShipmentStatusEnum.Delivered)
                return "Shipped or delivered shipments must be marked as returned before they can be refunded";

            if (state is (int)ShipmentStatusEnum.Cancelled or (int)ShipmentStatusEnum.Deleted)
                return "Cancelled or deleted shipments cannot be refunded";

            return null;   // Created, Updated, Approved, ReadyForShipping and Returned are allowed
        }

        /// <summary>
        /// A shipment can be marked as returned only if it physically left the warehouse (Shipped or Delivered).
        /// </summary>
        public static string? ValidateCanReturn(int state)
        {
            if (state != (int)ShipmentStatusEnum.Shipped && state != (int)ShipmentStatusEnum.Delivered)
                return "Only shipped or delivered shipments can be marked as returned.";

            return null;
        }
        /// <summary>
        /// A shipment can be edited only before payment and before approval.
        /// After that the price and the details are locked.
        /// </summary>
        public static string? ValidateCanEdit(bool isPaid, int state)
        {
            if (isPaid)
                return "A paid shipment can no longer be edited";

            if (state != (int)ShipmentStatusEnum.Created && state != (int)ShipmentStatusEnum.Updated)
                return "This shipment can no longer be edited";

            return null;
        }
    }
}


















//using Business.DTOS; // add whichever using your ShipmentStatusEnum lives in
//using Business.Services.Shipment.ManageShipmentsState;
//namespace Business.Rules
//{
//    /// <summary>
//    /// Single source of truth for "may this shipment be paid / refunded?".
//    /// Returns an error message, or null when the action is allowed.
//    /// </summary>
//    public static class ShipmentPaymentRules
//    {
//        public static string? ValidateCanPay(bool isPaid, int currentState)
//        {
//            if (isPaid)
//                return "This shipment is already paid";

//            // Whitelist: only open shipments can take payment.
//            if (currentState != (int)ShipmentStatusEnum.Created &&
//                currentState != (int)ShipmentStatusEnum.Updated)
//                return "This shipment can no longer be paid";

//            return null;
//        }

//        public static string? ValidateCanRefund(bool isPaid, int currentState)
//        {
//            if (currentState == (int)ShipmentStatusEnum.Refunded)
//                return "This shipment was already refunded";

//            if (!isPaid)
//                return "Only paid shipments can be refunded";

//            if (currentState == (int)ShipmentStatusEnum.Shipped ||
//                currentState == (int)ShipmentStatusEnum.Delivered ||
//                currentState == (int)ShipmentStatusEnum.Cancelled ||
//                currentState == (int)ShipmentStatusEnum.Returned ||
//                currentState == (int)ShipmentStatusEnum.Deleted)
//                return "Shipments that are shipped, delivered, or already closed cannot be refunded";

//            return null;
//        }
//    }
//}