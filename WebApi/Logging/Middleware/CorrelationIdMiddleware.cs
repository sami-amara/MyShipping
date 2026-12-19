using Serilog.Context;
using System.Text.RegularExpressions;

namespace WebApi.Logging.Middleware
{
    /// <summary>
    /// Gives every request a correlation id, stores it, returns it in the response header
    /// and adds it to every Serilog line written while the request is handled.
    /// </summary>
    public class CorrelationIdMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly ILogger<CorrelationIdMiddleware> _logger;
        private const string CorrelationIdHeader = "X-Correlation-ID";
        private const string CorrelationIdProperty = "CorrelationId";

        // Letters, digits, "-" and "_", 8 to 64 characters. Covers GUIDs (with or without dashes).
        private static readonly Regex ValidCorrelationId = new("^[A-Za-z0-9_-]{8,64}$", RegexOptions.Compiled);

        public CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
        {
            _next = next;
            _logger = logger;
        }
   

        public async Task InvokeAsync(HttpContext context)
        {
            var correlationId = ResolveCorrelationId(context, out var source, out var rejectedLength);

            // From here on, every log line written in this request carries the id.
            using (LogContext.PushProperty(CorrelationIdProperty, correlationId))
            {
                // Available to any code in this request: HttpContext.Items["CorrelationId"]
                context.Items[CorrelationIdProperty] = correlationId;

                // Runs later, just before the response starts being sent.
                context.Response.OnStarting(() =>
                {
                    //_logger.LogInformation("--- [3] CorrelationId: OnStarting callback runs now (adds the response header)");

                    if (!context.Response.Headers.ContainsKey(CorrelationIdHeader))
                    {
                        context.Response.Headers.Append(CorrelationIdHeader, correlationId);
                    }
                    return Task.CompletedTask;
                });

                // Logged after the push, so this line carries the new id.
                //if (rejectedLength.HasValue)
                //{
                //    _logger.LogWarning("Rejected invalid X-Correlation-ID header (length {Length}); generated a new one.", rejectedLength.Value);
                //}

                //_logger.LogInformation(">>> [3] CorrelationId: BEFORE next | id source: {Source} | {Method} {Path}",
                //    source, context.Request.Method, context.Request.Path);

                await _next(context);

                //_logger.LogInformation("<<< [3] CorrelationId: AFTER next | status {StatusCode}",
                //    context.Response.StatusCode);
            }
        }
        
        
    
        /// <summary>
        /// Uses the client's X-Correlation-ID when it has a safe shape, otherwise generates a new one.
        /// </summary>
        private static string ResolveCorrelationId(HttpContext context, out string source, out int? rejectedLength)
        {
            rejectedLength = null;

            if (context.Request.Headers.TryGetValue(CorrelationIdHeader, out var headerValue))
            {
                var incoming = headerValue.ToString();

                if (ValidCorrelationId.IsMatch(incoming))
                {
                    source = "client header";
                    return incoming;
                }

                // Present but unsafe or malformed: never trust it, never log its content.
                rejectedLength = incoming.Length;
                source = "generated (client header was invalid)";
            }
            else
            {
                source = "generated (no header sent)";
            }

            var newCorrelationId = Guid.NewGuid().ToString("N");
            context.Request.Headers[CorrelationIdHeader] = newCorrelationId; // later code reading the header sees the clean value
            return newCorrelationId;
        }
    }

    public static class CorrelationIdMiddlewareExtensions
    {
        public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder app)
        {
            return app.UseMiddleware<CorrelationIdMiddleware>();
        }
    }
}







