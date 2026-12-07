namespace Business.Constants
{
    /// <summary>
    /// The EventType values the security logger attaches to log events
    /// (for example LOGIN_SUCCESS). Both log filters use this one list to decide
    /// whether an event belongs in security.txt / the SQL Log table or in app.txt.
    ///
    /// Not to be confused with AuditActions: those are the values stored in the
    /// AccountAuditLogs table. They are different things with different formats.
    /// </summary>
    public static class SecurityEventTypes
    {
        public const string LoginSuccess = "LOGIN_SUCCESS";
        public const string LoginFailed = "LOGIN_FAILED";
        public const string RegistrationSuccess = "REGISTRATION_SUCCESS";
        public const string RegistrationFailed = "REGISTRATION_FAILED";

        public const string TokenRotation = "TOKEN_ROTATION";
        public const string TokenRotated = "TOKEN_ROTATED";
        public const string TokenReuseDetected = "TOKEN_REUSE_DETECTED";
        public const string TokenRefreshFailed = "TOKEN_REFRESH_FAILED";
        public const string AllTokensRevoked = "ALL_TOKENS_REVOKED";

        public const string PasswordReset = "PASSWORD_RESET";
        public const string PasswordResetSuccess = "PASSWORD_RESET_SUCCESS";
        public const string PasswordResetFailed = "PASSWORD_RESET_FAILED";
        public const string PasswordResetRequested = "PASSWORD_RESET_REQUESTED";
        public const string PasswordChangeSuccess = "PASSWORD_CHANGE_SUCCESS";
        public const string PasswordChangeFailed = "PASSWORD_CHANGE_FAILED";

        public const string EmailConfirmationSent = "EMAIL_CONFIRMATION_SENT";
        public const string EmailConfirmed = "EMAIL_CONFIRMED";
        public const string EmailConfirmationFailed = "EMAIL_CONFIRMATION_FAILED";
        public const string Logout = "LOGOUT";

        public const string AccountLockout = "ACCOUNT_LOCKOUT";
        public const string AccountLockoutEnded = "ACCOUNT_LOCKOUT_ENDED";
        public const string AccountLocked = "ACCOUNT_LOCKED";

        public const string RateLimitRecovery = "RATE_LIMIT_RECOVERY";
        public const string RateLimitBreach = "RATE_LIMIT_BREACH";
        public const string SuspiciousActivity = "SUSPICIOUS_ACTIVITY";
        public const string AccessDenied = "ACCESS_DENIED";
        public const string SecurityException = "SECURITY_EXCEPTION";
        public const string ShipmentStatusChanged = "SHIPMENT_STATUS_CHANGED";

        public const string ReactivationCodeSent = "REACTIVATION_CODE_SENT";
        public const string ReactivationCodeFailed = "REACTIVATION_CODE_FAILED";
        public const string AccountReactivated = "ACCOUNT_REACTIVATED";

        /// <summary>Shipment events are built from the status, for example SHIPMENT_APPROVED.</summary>
        public const string ShipmentPrefix = "SHIPMENT_";

        // Routine lifecycle events: normal workflow, not security incidents. They go to app.txt,
        // appear in the Shipment Audit Timeline, and are hidden from the Security Audit page.
        public const string ShipmentCreated = "SHIPMENT_CREATED";
        public const string ShipmentUpdated = "SHIPMENT_UPDATED";
        public const string ShipmentApproved = "SHIPMENT_APPROVED";
        public const string ShipmentReadyForShipping = "SHIPMENT_READYFORSHIPPING";
        public const string ShipmentShipped = "SHIPMENT_SHIPPED";
        public const string ShipmentDelivered = "SHIPMENT_DELIVERED";

        /// <summary>The single list of routine shipment events, used by SecurityAuditService.</summary>
        public static readonly HashSet<string> RoutineShipmentEvents = new(StringComparer.OrdinalIgnoreCase)
        {
            ShipmentCreated, ShipmentUpdated, ShipmentApproved,
            ShipmentReadyForShipping, ShipmentShipped, ShipmentDelivered
        };

        // Only the sensitive shipment outcomes are security events (security.txt + Security Audit).
        // Created, Updated, Approved, ReadyForShipping, Shipped and Delivered are routine,
        // so they are NOT listed and stay in app.txt.
        public const string ShipmentDeleted = "SHIPMENT_DELETED";
        public const string ShipmentRefunded = "SHIPMENT_REFUNDED";
        public const string ShipmentReturned = "SHIPMENT_RETURNED";
        public const string ShipmentCancelled = "SHIPMENT_CANCELLED";
        // A business rule said no (for example refunding a shipped shipment). Not an access problem:
        // the user was allowed to try. Shown in the Security Audit page and written to security.txt.
        public const string RefundRejected = "REFUND_REJECTED";
        public const string ShipmentEditRejected = "SHIPMENT_EDIT_REJECTED";
        public const string ShipmentDeleteRejected = "SHIPMENT_DELETE_REJECTED";
        public static string ForShipmentStatus(string status) =>
            ShipmentPrefix + status.ToUpperInvariant();

        // The single list both filters read. Case-insensitive, and a set lookup instead of
        // scanning an array on every log event.
        private static readonly HashSet<string> Markers = new(StringComparer.OrdinalIgnoreCase)
        {
            LoginSuccess, LoginFailed, RegistrationSuccess, RegistrationFailed,
            TokenRotation, TokenRotated, TokenReuseDetected, TokenRefreshFailed, AllTokensRevoked,
            PasswordReset, PasswordResetSuccess, PasswordResetFailed, PasswordResetRequested,
            PasswordChangeSuccess, PasswordChangeFailed,
            EmailConfirmationSent, EmailConfirmed, EmailConfirmationFailed, Logout,
            AccountLockout, AccountLockoutEnded, AccountLocked,
            RateLimitRecovery, RateLimitBreach, SuspiciousActivity, AccessDenied, SecurityException, ShipmentStatusChanged,
            ShipmentDeleted, ShipmentRefunded, ShipmentReturned, ShipmentCancelled,
            ReactivationCodeSent, ReactivationCodeFailed, AccountReactivated,
            ShipmentDeleted, ShipmentRefunded, ShipmentReturned, ShipmentCancelled,
            RefundRejected, ShipmentEditRejected,ShipmentDeleteRejected,
            // These three are message text, not event types. They were in the old lists, so they
            // stay to keep behaviour identical. Remove them once you confirm no logger uses them.
            "account locked", "locked out", "Too many requests"
        };

        public static bool IsSecurityEvent(string? eventType) =>
            !string.IsNullOrEmpty(eventType) && Markers.Contains(eventType);
    }
}
























//namespace Business.Constants
//{
//    /// <summary>
//    /// The EventType values the security logger attaches to log events
//    /// (for example LOGIN_SUCCESS). Both log filters use this one list to decide
//    /// whether an event belongs in security.txt / the SQL Log table or in app.txt.
//    ///
//    /// Not to be confused with AuditActions: those are the values stored in the
//    /// AccountAuditLogs table. They are different things with different formats.
//    /// </summary>
//    public static class SecurityEventTypes
//    {
//        public const string LoginSuccess = "LOGIN_SUCCESS";
//        public const string LoginFailed = "LOGIN_FAILED";
//        public const string RegistrationSuccess = "REGISTRATION_SUCCESS";
//        public const string RegistrationFailed = "REGISTRATION_FAILED";

//        public const string TokenRotation = "TOKEN_ROTATION";
//        public const string TokenRotated = "TOKEN_ROTATED";
//        public const string TokenReuseDetected = "TOKEN_REUSE_DETECTED";
//        public const string TokenRefreshFailed = "TOKEN_REFRESH_FAILED";
//        public const string AllTokensRevoked = "ALL_TOKENS_REVOKED";

//        public const string PasswordReset = "PASSWORD_RESET";
//        public const string PasswordResetSuccess = "PASSWORD_RESET_SUCCESS";
//        public const string PasswordResetFailed = "PASSWORD_RESET_FAILED";
//        public const string PasswordResetRequested = "PASSWORD_RESET_REQUESTED";
//        public const string PasswordChangeSuccess = "PASSWORD_CHANGE_SUCCESS";
//        public const string PasswordChangeFailed = "PASSWORD_CHANGE_FAILED";

//        public const string EmailConfirmationSent = "EMAIL_CONFIRMATION_SENT";
//        public const string EmailConfirmed = "EMAIL_CONFIRMED";
//        public const string EmailConfirmationFailed = "EMAIL_CONFIRMATION_FAILED";
//        public const string Logout = "LOGOUT";

//        public const string AccountLockout = "ACCOUNT_LOCKOUT";
//        public const string AccountLockoutEnded = "ACCOUNT_LOCKOUT_ENDED";
//        public const string AccountLocked = "ACCOUNT_LOCKED";

//        public const string RateLimitRecovery = "RATE_LIMIT_RECOVERY";
//        public const string RateLimitBreach = "RATE_LIMIT_BREACH";
//        public const string SuspiciousActivity = "SUSPICIOUS_ACTIVITY";
//        public const string SecurityException = "SECURITY_EXCEPTION";
//        public const string ShipmentStatusChanged = "SHIPMENT_STATUS_CHANGED";

//        public const string ReactivationCodeSent = "REACTIVATION_CODE_SENT";
//        public const string ReactivationCodeFailed = "REACTIVATION_CODE_FAILED";
//        public const string AccountReactivated = "ACCOUNT_REACTIVATED";

//        /// <summary>Shipment events are built from the status, for example SHIPMENT_APPROVED.</summary>
//        public const string ShipmentPrefix = "SHIPMENT_";

//        // Routine lifecycle events: normal workflow, not security incidents. They go to app.txt,
//        // appear in the Shipment Audit Timeline, and are hidden from the Security Audit page.
//        public const string ShipmentCreated = "SHIPMENT_CREATED";
//        public const string ShipmentUpdated = "SHIPMENT_UPDATED";
//        public const string ShipmentApproved = "SHIPMENT_APPROVED";
//        public const string ShipmentReadyForShipping = "SHIPMENT_READYFORSHIPPING";
//        public const string ShipmentShipped = "SHIPMENT_SHIPPED";
//        public const string ShipmentDelivered = "SHIPMENT_DELIVERED";

//        /// <summary>The single list of routine shipment events, used by SecurityAuditService.</summary>
//        public static readonly HashSet<string> RoutineShipmentEvents = new(StringComparer.OrdinalIgnoreCase)
//        {
//            ShipmentCreated, ShipmentUpdated, ShipmentApproved,
//            ShipmentReadyForShipping, ShipmentShipped, ShipmentDelivered
//        };

//        // Only the sensitive shipment outcomes are security events (security.txt + Security Audit).
//        // Created, Updated, Approved, ReadyForShipping, Shipped and Delivered are routine,
//        // so they are NOT listed and stay in app.txt.
//        public const string ShipmentDeleted = "SHIPMENT_DELETED";
//        public const string ShipmentRefunded = "SHIPMENT_REFUNDED";
//        public const string ShipmentReturned = "SHIPMENT_RETURNED";
//        public const string ShipmentCancelled = "SHIPMENT_CANCELLED";

//        public static string ForShipmentStatus(string status) =>
//            ShipmentPrefix + status.ToUpperInvariant();

//        // The single list both filters read. Case-insensitive, and a set lookup instead of
//        // scanning an array on every log event.
//        private static readonly HashSet<string> Markers = new(StringComparer.OrdinalIgnoreCase)
//        {
//            LoginSuccess, LoginFailed, RegistrationSuccess, RegistrationFailed,
//            TokenRotation, TokenRotated, TokenReuseDetected, TokenRefreshFailed, AllTokensRevoked,
//            PasswordReset, PasswordResetSuccess, PasswordResetFailed, PasswordResetRequested,
//            PasswordChangeSuccess, PasswordChangeFailed,
//            EmailConfirmationSent, EmailConfirmed, EmailConfirmationFailed, Logout,
//            AccountLockout, AccountLockoutEnded, AccountLocked,
//            RateLimitRecovery, RateLimitBreach, SuspiciousActivity, SecurityException, ShipmentStatusChanged,
//            ShipmentDeleted, ShipmentRefunded, ShipmentReturned, ShipmentCancelled,
//            ReactivationCodeSent, ReactivationCodeFailed, AccountReactivated,

//            // These three are message text, not event types. They were in the old lists, so they
//            // stay to keep behaviour identical. Remove them once you confirm no logger uses them.
//            "account locked", "locked out", "Too many requests"
//        };

//        public static bool IsSecurityEvent(string? eventType) =>
//            !string.IsNullOrEmpty(eventType) && Markers.Contains(eventType);
//    }
//}



















