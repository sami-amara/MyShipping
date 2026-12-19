using Serilog.Context;
using System.Diagnostics;
using System.Security.Claims;

namespace WebApi.Logging.Middleware
{
    /// <summary>
    /// Logs the status and duration of API requests.
    /// 5xx responses are always logged; everything else only when slower than the threshold.
    /// It never touches the request or response body.
    /// </summary>
    public class RequestResponseLoggingMiddleware
    {
        private const int SlowRequestThresholdMs = 2000;
        private static readonly string[] SkippedFragments = { "/health", "/swagger", "/favicon" };

        private readonly RequestDelegate _next;
        private readonly ILogger<RequestResponseLoggingMiddleware> _logger;

        public RequestResponseLoggingMiddleware(RequestDelegate next,
            ILogger<RequestResponseLoggingMiddleware> logger)
        {
            _next = next;
            _logger = logger;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            // Not an /api request (Swagger, static files...): this middleware stays silent by design.
            if (ShouldSkip(context.Request.Path))
            {
                await _next(context);
                return;
            }

            //_logger.LogInformation(">>> [4] RequestLogging: BEFORE next (stopwatch starts)");
            var stopwatch = Stopwatch.StartNew();

            try
            {
                await _next(context);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled exception in {Method} {Path}",
                    context.Request.Method, context.Request.Path);
                throw;
            }

            stopwatch.Stop();
            //_logger.LogInformation("<<< [4] RequestLogging: AFTER next | stopwatch stopped at {ElapsedMilliseconds}ms",
                //stopwatch.ElapsedMilliseconds);

            LogResponse(context, stopwatch.ElapsedMilliseconds);
        }

        private static bool ShouldSkip(PathString path)
        {
            if (!path.StartsWithSegments("/api"))
                return true;

            var value = path.Value ?? string.Empty;
            return SkippedFragments.Any(f => value.Contains(f, StringComparison.OrdinalIgnoreCase));
        }

        private void LogResponse(HttpContext context, long elapsedMs)
        {
            var status = context.Response.StatusCode;
            var isServerError = status >= 500;
            var isSlow = elapsedMs > SlowRequestThresholdMs;

            // Fast successes and fast client errors are not logged (noise reduction).
            if (!isServerError && !isSlow)
            {
                //_logger.LogInformation("[4] RequestLogging: status {StatusCode} in {ElapsedMilliseconds}ms is fast and not a 5xx -> no HTTP Response line written (by design)",
                  //  status, elapsedMs);
                return;
            }

            // Authentication has already run by now, so the user is known.
            var userId = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "anonymous";
            var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

            using (LogContext.PushProperty("UserId", userId))
            using (LogContext.PushProperty("IpAddress", ip))
            using (LogContext.PushProperty("EventType", "HttpResponseSent"))
            using (LogContext.PushProperty("ResponseTime", elapsedMs))
            {
                if (isServerError)
                {
                    _logger.LogError(
                        "HTTP Response: {Method} {Path} | Status: {StatusCode} | Duration: {ElapsedMilliseconds}ms",
                        context.Request.Method, context.Request.Path, status, elapsedMs);
                }
                else
                {
                    _logger.LogWarning(
                        "HTTP Response: {Method} {Path} | Status: {StatusCode} | Duration: {ElapsedMilliseconds}ms (SLOW)",
                        context.Request.Method, context.Request.Path, status, elapsedMs);
                }
            }
        }
    }
}













