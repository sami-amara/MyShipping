using Business.DTOS;
using Business.Services.Shipment.ManageShipmentsState;
using Microsoft.AspNetCore.Html;
using System.Text.Encodings.Web;

namespace UI.Helpers
{
    /// <summary>
    /// Helper methods for rendering shipment-related UI elements.
    /// Badge styles live in wwwroot/Admin/assets/css/status-badges.css.
    /// </summary>
    public static class ShipmentHelpers
    {
        private static IHtmlContent Badge(string tone, string icon, string text)
        {
            var encodedText = HtmlEncoder.Default.Encode(text);
            return new HtmlString($"<span class=\"badge-soft badge-soft-{tone}\"><i class=\"mdi {icon}\"></i>{encodedText}</span>");
        }

        /// <summary>Badge for a shipment's current status.</summary>
        public static IHtmlContent StatusBadge(ShippmentDto? shipment)
        {
            if (shipment == null) return Badge("neutral", "mdi-help-circle", "-");

            var (tone, icon, text) = GetStatusBadge(shipment);
            return Badge(tone, icon, text);
        }

        /// <summary>Badge for a shipment event type, as stored in the audit timeline.</summary>
        public static IHtmlContent StatusBadge(string? shipmentEventType)
        {
            if (string.IsNullOrWhiteSpace(shipmentEventType)) return Badge("neutral", "mdi-help-circle", "-");

            var (tone, icon, text) = shipmentEventType switch
            {
                "Created" => ("neutral", "mdi-file-document-outline", "Created"),
                "Updated" => ("neutral", "mdi-update", "Updated"),
                "Approved" => ("primary", "mdi-check-circle", "Approved"),
                "ReadyForShipping" => ("primary", "mdi-package-variant", "Ready"),
                "Shipped" => ("info", "mdi-truck-delivery", "Shipped"),
                "Delivered" => ("success", "mdi-inbox-arrow-down", "Delivered"),
                "Cancelled" => ("danger", "mdi-close-circle", "Cancelled"),
                "Deleted" => ("danger", "mdi-delete", "Deleted"),
                "Returned" => ("warning", "mdi-keyboard-return", "Returned"),
                "Refunded" => ("warning", "mdi-cash-refund", "Refunded"),
                _ => ("neutral", "mdi-help-circle", shipmentEventType)
            };

            return Badge(tone, icon, text);
        }
   

        private static (string tone, string icon, string text) GetStatusBadge(ShippmentDto shipment)
        {
            if (Enum.IsDefined(typeof(ShipmentStatusEnum), shipment.CurrentState))
            {
                var status = (ShipmentStatusEnum)shipment.CurrentState;
                return status switch
                {
                    ShipmentStatusEnum.Deleted => ("danger", "mdi-delete", AppResource.Labels.Deleted ?? "Deleted"),
                    ShipmentStatusEnum.Created => ("neutral", "mdi-file-document-outline", AppResource.Labels.Created ?? "Created"),
                    ShipmentStatusEnum.Updated => ("neutral", "mdi-update", AppResource.Labels.Updated ?? "Updated"),
                    ShipmentStatusEnum.Approved => ("primary", "mdi-check-circle", AppResource.Labels.Approved ?? "Approved"),
                    ShipmentStatusEnum.ReadyForShipping => ("primary", "mdi-package-variant", AppResource.Labels.ReadyForShipping ?? "Ready for Shipping"),
                    ShipmentStatusEnum.Shipped => ("info", "mdi-truck-delivery", AppResource.Labels.Shipped ?? "Shipped"),
                    ShipmentStatusEnum.Delivered => ("success", "mdi-inbox-arrow-down", AppResource.Labels.Delivered ?? "Delivered"),
                    ShipmentStatusEnum.Cancelled => ("danger", "mdi-close-circle", AppResource.Labels.Cancelled ?? "Cancelled"),
                    ShipmentStatusEnum.Returned => ("warning", "mdi-keyboard-return", AppResource.Labels.Returned ?? "Returned"),
                    ShipmentStatusEnum.Refunded => ("warning", "mdi-cash-refund", AppResource.Labels.Refunded ?? "Refunded"),
                    _ => ("neutral", "mdi-help-circle", status.ToString())
                };
            }

            var raw = (shipment.Status ?? string.Empty).Trim();
            return string.IsNullOrEmpty(raw)
                ? ("neutral", "mdi-help-circle", "-")
                : ("neutral", "mdi-help-circle", raw);
        }

        /// <summary>Severity as a dot plus text (lighter than a filled badge).</summary>
        public static IHtmlContent SeverityBadge(string? severity)
        {
            var cssClass = (severity ?? string.Empty).ToLowerInvariant() switch
            {
                "critical" or "high" => "severity-critical",
                "warning" or "medium" => "severity-warning",
                _ => "severity-info"
            };

            var encodedText = HtmlEncoder.Default.Encode(severity ?? "-");
            return new HtmlString($"<span class=\"severity {cssClass}\">{encodedText}</span>");
        }
    }
}
























//using Business.DTOS;
//using Business.Services.Shipment.ManageShipmentsState;
//using Microsoft.AspNetCore.Html;
//using System.Text.Encodings.Web;

//namespace UI.Helpers
//{
//    /// <summary>
//    /// Helper methods for rendering shipment-related UI elements
//    /// </summary>
//    public static class ShipmentHelpers
//    {
//        /// <summary>
//        /// Renders a Bootstrap badge for shipment status
//        /// </summary>
//        /// <param name="shipment">The shipment to display status for</param>
//        /// <returns>HTML span element with badge styling</returns>
//        public static IHtmlContent StatusBadge(ShippmentDto? shipment)
//        {
//            if (shipment == null)
//            {
//                return new HtmlString("<span class=\"badge bg-secondary\" style=\"display: inline-flex; align-items: center; gap: 4px;\"><i class=\"mdi mdi-help-circle\"></i>-</span>");
//            }

//            var (cssClass, icon, text) = GetStatusBadge(shipment);
//            var encodedText = HtmlEncoder.Default.Encode(text);
//            return new HtmlString(
//                $"<span class=\"{cssClass}\" style=\"display: inline-flex; align-items: center; gap: 4px; justify-content: center;\">" +
//                $"<i class=\"mdi {icon}\"></i>{encodedText}</span>");
//        }



//        public static IHtmlContent StatusBadge(string? shipmentEventType)
//        {
//            if (string.IsNullOrWhiteSpace(shipmentEventType))
//            {
//                return new HtmlString(
//                    "<span class=\"badge bg-secondary\" style=\"display: inline-flex; align-items: center; gap: 4px;\">" +
//                    "<i class=\"mdi mdi-help-circle\"></i>-" +
//                    "</span>");
//            }

//            var (cssClass, icon, text) = shipmentEventType switch
//            {
//                "Created" => ("badge bg-warning text-dark", "mdi-file-document-outline", "Created"),
//                "Updated" => ("badge bg-info text-dark", "mdi-update", "Updated"),
//                "Approved" => ("badge bg-primary", "mdi-check-circle", "Approved"),
//                "ReadyForShipping" => ("badge bg-info text-dark", "mdi-package-variant", "Ready"),
//                "Shipped" => ("badge bg-primary", "mdi-truck-delivery", "Shipped"),
//                "Delivered" => ("badge bg-success", "mdi-inbox-arrow-down", "Delivered"),
//                "Cancelled" => ("badge bg-danger", "mdi-close-circle", "Cancelled"),
//                "Returned" => ("badge bg-dark", "mdi-keyboard-return", "Returned"),
//                "Refunded" => ("badge bg-secondary", "mdi-cash-refund", "Refunded"),
//                _ => ("badge bg-secondary", "mdi-help-circle", shipmentEventType)
//            };

//            var encodedText = HtmlEncoder.Default.Encode(text);

//            return new HtmlString(
//                $"<span class=\"{cssClass}\" style=\"display:inline-flex;align-items:center;gap:4px;justify-content:center;\">" +
//                $"<i class=\"mdi {icon}\"></i>{encodedText}</span>");
//        }


//        /// <summary>
//        /// Maps shipment status to badge CSS class and display text
//        /// </summary>
//        private static (string cls, string icon, string text) GetStatusBadge(ShippmentDto shipment)
//        {
//            var state = shipment.CurrentState;

//            // Check if state is a valid enum value
//            if (Enum.IsDefined(typeof(ShipmentStatusEnum), state))
//            {
//                var status = (ShipmentStatusEnum)state;
//                return status switch
//                {
//                    ShipmentStatusEnum.Deleted          => ("badge bg-secondary",          "mdi-delete",                 AppResource.Labels.Deleted           ?? "Deleted"),
//                    ShipmentStatusEnum.Created          => ("badge bg-warning text-dark",  "mdi-file-document-outline",  AppResource.Labels.Created           ?? "Created"),
//                    ShipmentStatusEnum.Updated          => ("badge bg-info text-dark",     "mdi-update",                 AppResource.Labels.Updated           ?? "Updated"),
//                    ShipmentStatusEnum.Approved         => ("badge bg-primary",            "mdi-check-circle",           AppResource.Labels.Approved          ?? "Approved"),
//                    ShipmentStatusEnum.ReadyForShipping => ("badge bg-info text-dark",     "mdi-package-variant",        AppResource.Labels.ReadyForShipping  ?? "Ready for Shipping"),
//                    ShipmentStatusEnum.Shipped          => ("badge bg-primary",            "mdi-truck-delivery",         AppResource.Labels.Shipped           ?? "Shipped"),
//                    ShipmentStatusEnum.Delivered        => ("badge bg-success",            "mdi-inbox-arrow-down",       AppResource.Labels.Delivered         ?? "Delivered"),
//                    ShipmentStatusEnum.Cancelled        => ("badge bg-danger",             "mdi-close-circle",           AppResource.Labels.Cancelled         ?? "Cancelled"),
//                    ShipmentStatusEnum.Returned         => ("badge bg-dark",               "mdi-keyboard-return",        AppResource.Labels.Returned          ?? "Returned"),
//                    ShipmentStatusEnum.Refunded         => ("badge bg-secondary",          "mdi-cash-refund",            AppResource.Labels.Refunded          ?? "Refunded"),
//                    _                                   => ("badge bg-info text-dark",     "mdi-help-circle",           status.ToString())
//                };
//            }

//            // Fallback to Status property if CurrentState is not a valid enum
//            var raw = (shipment.Status ?? string.Empty).Trim();
//            return string.IsNullOrEmpty(raw)
//                ? ("badge bg-secondary", "mdi-help-circle", "-")
//                : ("badge bg-info text-dark", "mdi-help-circle", raw);
//        }

//        /// <summary>
//        /// Renders a Bootstrap badge for audit event severity.
//        /// </summary>
//        public static IHtmlContent SeverityBadge(string? severity)
//        {
//            var cssClass = (severity ?? string.Empty).ToLowerInvariant() switch
//            {
//                "low" => "badge bg-success",
//                "medium" => "badge bg-warning text-dark",
//                "high" => "badge bg-danger",
//                "critical" => "badge bg-dark",
//                "information" => "badge bg-info text-dark",
//                "warning" => "badge bg-warning text-dark",
//                _ => "badge bg-secondary"
//            };

//            var encodedText = HtmlEncoder.Default.Encode(severity ?? "-");

//            return new HtmlString(
//                $"<span class=\"{cssClass}\">{encodedText}</span>");
//        }


//    }
//}