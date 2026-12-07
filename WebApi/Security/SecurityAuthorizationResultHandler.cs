using System.Security.Claims;
using Business.Contracts.Logging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace WebApi.Security
{
    /// <summary>
    /// Runs after the authorization check. ASP.NET's default handler already sends the 401/403;
    /// we call it unchanged and only ADD a security log entry when the answer is 403
    /// (the user is logged in, but their role is not allowed on this endpoint).
    ///
    /// 401 (not logged in / expired token) is deliberately not logged: it happens all the time
    /// when a 3-minute token expires and would flood the Security Audit page with noise.
    /// </summary>
    public class SecurityAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
    {
        private readonly AuthorizationMiddlewareResultHandler _defaultHandler = new();

        public async Task HandleAsync(
            RequestDelegate next,
            HttpContext context,
            AuthorizationPolicy policy,
            PolicyAuthorizationResult authorizeResult)
        {
            if (authorizeResult.Forbidden)
                TryLogAccessDenied(context);

            await _defaultHandler.HandleAsync(next, context, policy, authorizeResult);
        }

        private static void TryLogAccessDenied(HttpContext context)
        {
            try
            {
                var user = context.User;
                var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
                var email = user.FindFirstValue(ClaimTypes.Email) ?? user.Identity?.Name;
                var userRoles = string.Join(",", user.FindAll(ClaimTypes.Role).Select(c => c.Value));

                // The roles the endpoint asked for, e.g. "Admin,OperationManager".
                var requiredRoles = string.Join(" | ", context.GetEndpoint()?.Metadata
                    .GetOrderedMetadata<IAuthorizeData>()
                    .Select(a => a.Roles)
                    .Where(r => !string.IsNullOrWhiteSpace(r))
                    ?? Enumerable.Empty<string?>());

                var endpoint = $"{context.Request.Method} {context.Request.Path.Value}";
                if (endpoint.Length > 200) endpoint = endpoint[..200];

                var logger = context.RequestServices.GetService<ISecurityEventLogger>();
                logger?.LogAccessDenied(userId, email, endpoint, userRoles, requiredRoles);
            }
            catch
            {
                // Logging must never turn a clean 403 into a 500.
            }
        }
    }
}