using Business.Contracts;
using Business.Contracts.Exceptions;
using Business.Contracts.Logging;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Serilog.Context;
using System;
using System.Collections.Generic;
using System.Security.Authentication;
using System.Security.Claims;

namespace Business.Services.Logging.Filters
{
    /// <summary>
    /// Global exception filter for the WebApi. It does two jobs:
    ///   1. LOG every unhandled exception (security ones to security.txt, the rest to app.txt).
    ///   2. Return a safe RFC 7807 response. Only a BusinessRuleException may show its own message;
    ///      everything else gets a generic message plus a traceId the support team can search in the logs.
    /// </summary>
    public class ExceptionLoggingFilter : IExceptionFilter
    {
        private readonly ILogger<ExceptionLoggingFilter> _logger;
        private readonly ICurrentUser _currentUser;
        private readonly ISecurityEventLogger _securityEventLogger;

        public ExceptionLoggingFilter(
            ILogger<ExceptionLoggingFilter> logger,
            ICurrentUser currentUser,
            ISecurityEventLogger securityEventLogger)
        {
            _logger = logger;
            _currentUser = currentUser;
            _securityEventLogger = securityEventLogger;
        }
      
        public void OnException(ExceptionContext context)
        {
            if (context?.Exception == null)
                return;

            try
            {
                var exception = context.Exception;
                var httpContext = context.HttpContext;
                var request = httpContext.Request;

                // Same id that appears in the logs, so "traceId" in the response finds the log line.
                var correlationId = httpContext.Items.TryGetValue("CorrelationId", out var id) && id != null
                    ? id.ToString()!
                    : httpContext.TraceIdentifier;

                var userId = "anonymous";
                try { userId = _currentUser.GetLoggedInUser().ToString(); }
                catch { /* not authenticated */ }
              
                var email = httpContext.User?.FindFirst(ClaimTypes.Email)?.Value
                    ?? httpContext.User?.FindFirst("email")?.Value
                    ?? httpContext.User?.FindFirst(ClaimTypes.Name)?.Value
                    ?? "unknown";

                var ipAddress = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                var userAgent = request.Headers["User-Agent"].ToString();

                var category = CategorizeException(exception);
                var statusCode = DetermineStatusCode(exception);

            

                using (LogContext.PushProperty("CorrelationId", correlationId))
                using (LogContext.PushProperty("UserId", userId))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("IpAddress", ipAddress))
                using (LogContext.PushProperty("UserAgent", userAgent))
                using (LogContext.PushProperty("EventType", "ExceptionOccurred"))
                using (LogContext.PushProperty("ExceptionCategory", category.ToString()))
                {
                    if (exception is BusinessRuleException)
                    {
                        // Expected rejection, not a bug: one Warning line, no stack trace.
                        _logger.LogWarning(
                            "Business rule rejected {Method} {Path} | Correlation: {CorrelationId} | User: {UserId} | {Reason}",
                            request.Method, request.Path, correlationId, userId, exception.Message);
                    }
        
                    else if (IsSecurityRelevant(exception))
                    {
                        // security.txt ONLY
                        _securityEventLogger.LogSecurityException(
                            correlationId, exception, userId, email, ipAddress, request.Path);
                    }
                    else if (statusCode >= 500)
                    {
                        _logger.LogError(exception,
                            "Unhandled error in {Method} {Path} | Correlation: {CorrelationId} | User: {UserId} | Email: {Email}",
                            request.Method, request.Path, correlationId, userId, email);
                    }
                    else
                    {
                        _logger.LogWarning(exception,
                            "Request failed in {Method} {Path} | Correlation: {CorrelationId} | User: {UserId}",
                            request.Method, request.Path, correlationId, userId);
                    }
                }

                var problemDetails = CreateProblemDetails(exception, correlationId, statusCode, context);
                context.Result = new ObjectResult(problemDetails) { StatusCode = problemDetails.Status };
                context.ExceptionHandled = true;
            }
            catch
            {
                // If logging itself fails, let the framework handle the original exception.
                context.ExceptionHandled = false;
            }
        }
    
        private static ExceptionCategory CategorizeException(Exception exception)
        {
            return exception switch
            {
                BusinessRuleException => ExceptionCategory.BusinessLogicException,
                ArgumentException => ExceptionCategory.ValidationException,
                AuthenticationException or SecurityTokenException or UnauthorizedAccessException
                    => ExceptionCategory.SecurityException,
                KeyNotFoundException => ExceptionCategory.DataAccessException,
                TimeoutException or System.Net.Http.HttpRequestException or System.IO.IOException
                    => ExceptionCategory.InfrastructureException,
                _ => ExceptionCategory.UnknownException
            };
        }

        /// <summary>
        /// Status code by exception TYPE. A framework InvalidOperationException is a bug in our code,
        /// so it is a 500, not a 400 that blames the caller.
        /// </summary>
        private static int DetermineStatusCode(Exception exception)
        {
            return exception switch
            {
                BusinessRuleException => 400,
                ArgumentException => 400,
                AuthenticationException or SecurityTokenException => 401,   // who are you?
                UnauthorizedAccessException => 403,                          // I know who you are, but no
                KeyNotFoundException => 404,
                TimeoutException or System.Net.Http.HttpRequestException or System.IO.IOException => 503,
                _ => 500
            };
        }

        /// <summary>RFC 7807 response. Detail is the exception text ONLY for a BusinessRuleException.</summary>
        private static Microsoft.AspNetCore.Mvc.ProblemDetails CreateProblemDetails(
            Exception exception, string correlationId, int statusCode, ExceptionContext context)
        {
            var detail = exception is BusinessRuleException
                ? exception.Message
                : SafeMessageFor(statusCode);

            return new Microsoft.AspNetCore.Mvc.ProblemDetails
            {
                Type = $"https://api.myshipping.com/errors/{statusCode}",
                Title = "An error occurred processing your request",
                Detail = detail,
                Status = statusCode,
                Instance = context.HttpContext.Request.Path,
                Extensions = new Dictionary<string, object?>
                {
                    { "traceId", correlationId },
                    { "timestamp", DateTime.UtcNow.ToString("O") }
                }
            };
        }

        private static string SafeMessageFor(int statusCode) => statusCode switch
        {
            400 => "The request is not valid.",
            401 => "Authentication is required.",
            403 => "You are not allowed to do this.",
            404 => "The requested item was not found.",
            503 => "A required service is temporarily unavailable. Please try again later.",
            _ => "An unexpected error occurred. Please contact support and quote the trace id."
        };

        /// <summary>
        /// Security-related exceptions go to security.txt only. The message checks are kept from the
        /// old version so no existing routing changes; they are a candidate for removal later.
        /// </summary>
        private static bool IsSecurityRelevant(Exception ex)
        {
            return ex is AuthenticationException
                || ex is SecurityTokenException
                || ex is UnauthorizedAccessException
                || ex.Message.Contains("token", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("unauthorized", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("forbidden", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("access denied", StringComparison.OrdinalIgnoreCase);
        }
    }
}




















