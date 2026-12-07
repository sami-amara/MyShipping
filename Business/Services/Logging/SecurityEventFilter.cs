using Business.Constants;
using Serilog.Core;
using Serilog.Events;

namespace Business.Services.Logging
{
    /// <summary>
    /// Serilog filter that lets ONLY security-related events through to security.txt
    /// and the SQL Log table. Everything else (framework noise, operational logs,
    /// non-security errors) is blocked.
    ///
    /// An event is a security event when:
    /// - its EventType is listed in SecurityEventTypes, or
    /// - it comes from one of the security logger classes (Information and Warning only), or
    /// - it is explicitly marked ExceptionCategory = SecurityException.
    /// </summary>
    public class SecurityEventFilter : ILogEventFilter
    {
        // Matched against the SourceContext (the class that wrote the log line).
        // NOTE: these names may be out of date: the registered loggers live in
        // WebApi.Logging.SecurityLogger and Business.Services.Logging.SecurityLogger.
        private static readonly string[] SecurityNamespaces = new[]
        {
            "WebApi.Services.SecurityEventLogger",
            "WebApi.Services.SecurityEventLoggerBase",
            "Business.Services.SecurityEventLoggerBase",
            "UI.Services.SecurityEventLogger",
            "WebApi.Filters.RateLimitBreachLogger",
            "Business.Logging.Filters.ExceptionLoggingFilter"
        };

        public bool IsEnabled(LogEvent logEvent)
        {
            if (logEvent == null)
                return false;

            var eventType = logEvent.GetPropertyText("EventType");

            var isSecurityException = logEvent
                .GetPropertyText("ExceptionCategory")
                .Contains("SecurityException", StringComparison.OrdinalIgnoreCase);

            // Error and above: an explicit SecurityException, or a security event we log on purpose
            // (for example TOKEN_REUSE_DETECTED is written at Error level). Other errors stay out.
            if (logEvent.Level >= LogEventLevel.Error)
                return isSecurityException || SecurityEventTypes.IsSecurityEvent(eventType);

            // Debug and lower: never
            if (logEvent.Level < LogEventLevel.Information)
                return false;

            // Information and Warning
            if (SecurityEventTypes.IsSecurityEvent(eventType))
                return true;

            var sourceContext = logEvent.GetPropertyText("SourceContext");
            if (SecurityNamespaces.Any(ns => sourceContext.Contains(ns)))
                return true;

            // A SecurityException is accepted at Warning level, but not at Information level
            return logEvent.Level == LogEventLevel.Warning && isSecurityException;
        }
    }
}
























//using Serilog.Core;
//using Serilog.Events;
//using System.Diagnostics;

//namespace Business.Services.Logging
//{
//    /// <summary>
//    /// Custom Serilog filter that ONLY allows security-related events to write to security.txt.
//    /// Blocks ALL non-security exceptions and framework noise.
//    /// 
//    /// RULE: Only allow if ExceptionCategory == "SecurityException" OR EventType is a security marker
//    /// </summary>
//    public class SecurityEventFilter : ILogEventFilter
//    {
//        private static readonly string[] SecurityNamespaces = new[]
//        {
//            "WebApi.Services.SecurityEventLogger",
//            "WebApi.Services.SecurityEventLoggerBase",
//            "Business.Services.SecurityEventLoggerBase",
//            "UI.Services.SecurityEventLogger",
//            "WebApi.Filters.RateLimitBreachLogger",
//            "Business.Logging.Filters.ExceptionLoggingFilter"
//        };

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
//            var exceptionCategory = GetPropertyValue(logEvent, "ExceptionCategory");
//            var eventType = GetPropertyValue(logEvent, "EventType");
//            var sourceContext = GetPropertyValue(logEvent, "SourceContext");
//            var message = logEvent.MessageTemplate.Text;


//            // ✅ CRITICAL RULE: Block ALL errors/warnings that are NOT SecurityException
//            if (logEvent.Level >= LogEventLevel.Error)
//            {
//                // ✅ ALLOW: If explicitly marked as SecurityException
//                if (exceptionCategory.Contains("SecurityException", StringComparison.OrdinalIgnoreCase))
//                {
//                    return true;
//                }

//                // ❌ BLOCK: All other error-level events (non-security)
//                Debug.WriteLine($"   ❌ BLOCK: Error level but NOT SecurityException category (category={exceptionCategory})");
//                return false;
//            }

//            // ✅ For Warning level: Check if it's a security event
//            if (logEvent.Level == LogEventLevel.Warning)
//            {
//                // ✅ ALLOW: Security event markers
//                if (SecurityEventMarkers.Contains(eventType, StringComparer.OrdinalIgnoreCase))
//                {
//                    Debug.WriteLine($"   ✅ ALLOW: Security event marker (EventType={eventType})");
//                    return true;
//                }

//                // ✅ ALLOW: From security namespace
//                if (SecurityNamespaces.Any(ns => sourceContext.Contains(ns)))
//                {
//                    Debug.WriteLine($"   ✅ ALLOW: Security namespace");
//                    return true;
//                }

//                // ✅ ALLOW: SecurityException category
//                if (exceptionCategory.Contains("SecurityException", StringComparison.OrdinalIgnoreCase))
//                {
//                    Debug.WriteLine($"   ✅ ALLOW: SecurityException category (Warning)");
//                    return true;
//                }

//                // ❌ BLOCK: Non-security warnings
//                Debug.WriteLine($"   ❌ BLOCK: Warning but NOT security-related");
//                return false;
//            }

//            // ✅ For Information level: Only security-specific events
//            if (logEvent.Level == LogEventLevel.Information)
//            {
//                // ✅ ALLOW: Security event markers
//                if (SecurityEventMarkers.Contains(eventType, StringComparer.OrdinalIgnoreCase))
//                {
//                    Debug.WriteLine($"   ✅ ALLOW: Security event marker (Info)");
//                    return true;
//                }

//                // ✅ ALLOW: From security namespace
//                if (SecurityNamespaces.Any(ns => sourceContext.Contains(ns)))
//                {
//                    Debug.WriteLine($"   ✅ ALLOW: Security namespace (Info)");
//                    return true;
//                }

//                // ❌ BLOCK: Framework and operational info
//                Debug.WriteLine($"   ❌ BLOCK: Info level but NOT security-related");
//                return false;
//            }

//            // ❌ Block Debug and lower levels
//            Debug.WriteLine($"   ❌ BLOCK: Below Information level");
//            return false;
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






