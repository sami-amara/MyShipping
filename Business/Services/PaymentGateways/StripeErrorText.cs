using Stripe;

namespace Business.Services.PaymentGateways
{
    /// <summary>
    /// Decides which Stripe error text may be shown to a customer.
    /// Stripe documents card_error messages (e.g. "Your card was declined.") as customer-safe.
    /// Everything else (auth, rate limit, API errors) can expose internals, so it stays in the log.
    /// </summary>
    internal static class StripeErrorText
    {
        public const string Generic = "The payment provider could not process this request. Please try again later.";

        public static string ForCustomer(StripeException ex) =>
            ex.StripeError?.Type == "card_error" && !string.IsNullOrWhiteSpace(ex.StripeError.Message)
                ? ex.StripeError.Message
                : Generic;
    }
}