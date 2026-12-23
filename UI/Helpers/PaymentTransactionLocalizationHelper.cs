using AppResource;
using Microsoft.AspNetCore.Html;
using System.Globalization;
using System.Text.Encodings.Web;

namespace UI.Helpers
{
    public static class PaymentTransactionLocalizationHelper
    {


        private static readonly CultureInfo AmountCulture = CultureInfo.GetCultureInfo("en-US");

        public static string FormatAmount(decimal amount) => amount.ToString("C", AmountCulture);

        /// <summary>Status badge. Styles live in wwwroot/Admin/assets/css/status-badges.css.</summary>
        public static IHtmlContent StatusBadge(int status, string? statusName)
        {
            var (tone, icon) = status switch
            {
                0 => ("warning", "mdi-clock-outline"),
                1 => ("success", "mdi-check-circle-outline"),
                2 => ("danger", "mdi-close-circle-outline"),
                3 or 4 => ("warning", "mdi-cash-refund"),
                _ => ("neutral", "mdi-help-circle-outline")
            };

            var text = HtmlEncoder.Default.Encode(GetLocalizedStatus(status, statusName));
            return new HtmlString($"<span class=\"badge-soft badge-soft-{tone}\"><i class=\"mdi {icon}\"></i>{text}</span>");
        }


        public static string GetStatusColor(string? statusName)
        {
            return (statusName ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "completed" => "success",
                "pending" => "warning",
                "failed" => "danger",
                "refunded" => "secondary",
                _ => "secondary"
            };
        }

        public static string GetLocalizedStatus(int status, string? statusName)
        {
            return status switch
            {
                0 => Labels.Pending ?? "Pending",
                1 => Labels.Completed ?? "Completed",
                2 => Labels.Failed ?? "Failed",
                3 => Labels.Refunded ?? "Refunded",
                4 => ResourceTextHelper.L("PartiallyRefunded", "Partially Refunded"),
                _ => ResourceTextHelper.L("Unknown", statusName ?? "Unknown")
            };
        }

        public static string GetLocalizedPaymentMethod(string? paymentMethodName)
        {
            var normalized = string.IsNullOrWhiteSpace(paymentMethodName)
                ? ResourceTextHelper.L("NotAvailable", "N/A")
                : paymentMethodName.Trim();

            return normalized.ToLowerInvariant() switch
            {
                "paypal" => ResourceTextHelper.L("PaymentMethodPayPal", "PayPal"),
                "stripe" => ResourceTextHelper.L("PaymentMethodStripe", "Stripe"),
                "cash" => ResourceTextHelper.L("PaymentMethodCash", "Cash"),
                "credit card" => ResourceTextHelper.L("PaymentMethodCreditCard", "Credit Card"),
                _ => normalized
            };
        }
    }
}
