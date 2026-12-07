using Business.Constants;
using Serilog.Core;
using Serilog.Events;

namespace Business.Services.Logging
{
    /// <summary>
    /// Serilog filter that keeps security events OUT of app.txt.
    /// It is the inverse of SecurityEventFilter, and it reads the same SecurityEventTypes list,
    /// so adding a new event type in one place updates both log files.
    ///
    /// Blocks events whose EventType is a security event type, or whose
    /// ExceptionCategory is SecurityException. Allows everything else.
    /// </summary>
    public class NonSecurityEventFilter : ILogEventFilter
    {
        public bool IsEnabled(LogEvent logEvent)
        {
            if (logEvent == null)
                return false;

            if (SecurityEventTypes.IsSecurityEvent(logEvent.GetPropertyText("EventType")))
                return false;

            if (logEvent.GetPropertyText("ExceptionCategory")
                    .Contains("SecurityException", StringComparison.OrdinalIgnoreCase))
                return false;

            return true;
        }
    }
}



















//using Serilog.Core;
//using Serilog.Events;

//namespace Business.Services.Logging
//{
//    /// <summary>
//    /// Custom Serilog filter that BLOCKS security-related events from app.txt.
//    /// Allows ONLY non-security application events to be written to the app.txt log file.
//    /// This is the INVERSE of SecurityEventFilter for proper log separation.
//    /// 
//    /// BLOCKS all events with:
//    /// - EventType containing security markers (LOGIN_SUCCESS, LOGOUT, PASSWORD_RESET, etc.)
//    /// - ExceptionCategory == "SecurityException"
//    /// - Coming from security-related namespaces
//    /// </summary>
//    public class NonSecurityEventFilter : ILogEventFilter
//    {
//        private static readonly string[] SecurityEventMarkers = new[]
//        {
//            "LOGIN_SUCCESS", "LOGIN_FAILED", "REGISTRATION_SUCCESS", "REGISTRATION_FAILED",
//            "TOKEN_ROTATION", "TOKEN_REUSE_DETECTED", "TOKEN_REFRESH_FAILED", "ALL_TOKENS_REVOKED",
//            "PASSWORD_RESET", "PASSWORD_RESET_FAILED", "PASSWORD_RESET_REQUESTED",
//            "EMAIL_CONFIRMED", "LOGOUT", "ACCOUNT_LOCKOUT", "ACCOUNT_LOCKOUT_ENDED","RATE_LIMIT_RECOVERY",
//            "RATE_LIMIT_BREACH", "SUSPICIOUS_ACTIVITY", "account locked", "locked out", "Too many requests",
//            "SECURITY_EXCEPTION","TOKEN_ROTATED","PASSWORD_RESET_SUCCESS","ACCOUNT_LOCKED","SHIPMENT_STATUS_CHANGED",
//            "REACTIVATION_CODE_SENT", "REACTIVATION_CODE_FAILED", "ACCOUNT_REACTIVATED"
//        };



//        public bool IsEnabled(LogEvent logEvent)
//        {
//            if (logEvent == null)
//                return false;

//            // Extract properties
//            var eventType = GetPropertyValue(logEvent, "EventType");
//            var exceptionCategory = GetPropertyValue(logEvent, "ExceptionCategory");

//            // ✅ BLOCK ALL security-related events at ANY log level

//            // ❌ BLOCK: If EventType is a security marker
//            if (SecurityEventMarkers.Contains(eventType, StringComparer.OrdinalIgnoreCase))
//            {
//                return false;
//            }

//            // ❌ BLOCK: If ExceptionCategory is SecurityException
//            if (exceptionCategory.Contains("SecurityException", StringComparison.OrdinalIgnoreCase))
//            {
//                return false;
//            }

//            // ✅ ALLOW: Everything else (framework logs, operational events, non-security exceptions)
//            return true;
//        }

//        /// <summary>
//        /// Helper to safely extract property value from LogEvent.
//        /// </summary>
//        private string GetPropertyValue(LogEvent logEvent, string propertyName)
//        {
//            if (logEvent.Properties.TryGetValue(propertyName, out var prop))
//            {
//                return prop.ToString().Trim('"');
//            }
//            return "NOT_SET";
//        }
//    }
//}


