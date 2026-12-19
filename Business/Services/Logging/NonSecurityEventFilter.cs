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













