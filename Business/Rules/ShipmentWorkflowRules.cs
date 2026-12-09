using Business.Services.Shipment.ManageShipmentsState;

namespace Business.Rules
{
    /// <summary>
    /// Single source of truth for the order of the shipment workflow:
    /// Created/Updated -> Approved -> ReadyForShipping -> Shipped -> Delivered.
    /// Each method returns an error message, or null when the step is allowed.
    /// </summary>
    public static class ShipmentWorkflowRules
    {
        public static string? ValidateCanApprove(bool isPaid, int state)
        {
            if (!isPaid)
                return "Shipment must be paid before it can be approved.";

            if (state != (int)ShipmentStatusEnum.Created && state != (int)ShipmentStatusEnum.Updated)
                return "Only newly created or edited shipments can be approved.";

            return null;
        }

        public static string? ValidateCanMarkReady(bool isPaid, int state)
        {
            if (!isPaid)
                return "Shipment must be paid before it can be marked as ready for shipping.";

            if (state != (int)ShipmentStatusEnum.Approved)
                return "Only approved shipments can be marked as ready for shipping.";

            return null;
        }

        public static string? ValidateCanShip(bool isPaid, int state)
        {
            if (!isPaid)
                return "Shipment must be paid before it can be shipped.";

            if (state != (int)ShipmentStatusEnum.ReadyForShipping)
                return "Only shipments that are ready for shipping can be marked as shipped.";

            return null;
        }

        public static string? ValidateCanDeliver(bool isPaid, int state)
        {
            if (!isPaid)
                return "Shipment must be paid before it can be delivered.";

            if (state != (int)ShipmentStatusEnum.Shipped)
                return "Only shipped shipments can be marked as delivered.";

            return null;
        }
    }
}