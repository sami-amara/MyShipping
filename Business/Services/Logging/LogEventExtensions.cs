using Serilog.Events;

namespace Business.Services.Logging
{
    internal static class LogEventExtensions
    {
        /// <summary>
        /// Reads a property from the log event as plain text, or "NOT_SET" when it is missing.
        /// Shared by SecurityEventFilter and NonSecurityEventFilter.
        /// </summary>
        public static string GetPropertyText(this LogEvent logEvent, string propertyName)
        {
            return logEvent.Properties.TryGetValue(propertyName, out var property)
                ? property.ToString().Trim('"')
                : "NOT_SET";
        }
    }
}