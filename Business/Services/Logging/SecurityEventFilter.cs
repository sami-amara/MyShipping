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






























