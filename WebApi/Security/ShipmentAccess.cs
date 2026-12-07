using System.Security.Claims;
using Business.Constants;
using Business.DTOS;

namespace WebApi.Security
{
    /// <summary>
    /// One place for the "who may see / touch this shipment?" rules, so every controller
    /// applies the same rule instead of each one inventing its own.
    /// </summary>
    public static class ShipmentAccess
    {
        /// <summary>For [Authorize(Roles = ShipmentAccess.StaffRoles)].</summary>
        public const string StaffRoles =
            $"{RoleNames.Admin},{RoleNames.Reviewer},{RoleNames.Operation},{RoleNames.OperationManager}";

        /// <summary>Staff work on everybody's shipments. A normal customer does not.</summary>
        public static bool IsStaff(this ClaimsPrincipal user) =>
            user.IsInRole(RoleNames.Admin)
            || user.IsInRole(RoleNames.Reviewer)
            || user.IsInRole(RoleNames.Operation)
            || user.IsInRole(RoleNames.OperationManager);

        /// <summary>Staff can view any shipment; a customer can view only the ones they created.</summary>
        public static bool CanView(this ClaimsPrincipal user, ShippmentDto shipment, Guid userId) =>
            user.IsStaff() || shipment.CreatedBy == userId;

        /// <summary>Only the owner (or an Admin) may edit or pay for a shipment.</summary>
        public static bool IsOwnerOrAdmin(this ClaimsPrincipal user, ShippmentDto shipment, Guid userId) =>
            user.IsInRole(RoleNames.Admin) || shipment.CreatedBy == userId;
    }
}