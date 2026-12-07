
using Business.Constants;
using Business.Contracts.Logging;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog.Context;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace Business.Services.Logging.SecurityLogger
{
    /// <summary>
    /// Abstract base class for centralized security event logging.
    /// Consolidates security event logging logic for WebApi and UI projects.
    ///
    /// Provides:
    /// - Login/Registration events
    /// - Token lifecycle events
    /// - Password management events
    /// - Email confirmation events
    /// - Logout/Account management events
    /// - IP address and User-Agent enrichment
    /// - Correlation ID integration
    ///
    /// Event type names come from SecurityEventTypes, the same list the log filters use.
    /// </summary>
    public abstract class SecurityEventLoggerBase : ISecurityEventLogger
    {
        protected readonly ILogger<SecurityEventLoggerBase> _logger;
        protected readonly IHttpContextAccessor? _httpContextAccessor;
        protected readonly IServiceProvider? _serviceProvider;

        protected SecurityEventLoggerBase(ILogger<SecurityEventLoggerBase> logger,
            IHttpContextAccessor? httpContextAccessor = null,
            IServiceProvider? serviceProvider = null)
        {
            _logger = logger;
            _httpContextAccessor = httpContextAccessor;
            _serviceProvider = serviceProvider;
        }

        /// <summary>
        /// Extracts the client IP address from the current HTTP context.
        /// </summary>
        protected string GetClientIp()
        {
            try
            {
                var context = _httpContextAccessor?.HttpContext;
                return context?.Connection?.RemoteIpAddress?.ToString() ?? "Unknown";
            }
            catch
            {
                return "Unknown";
            }
        }

        /// <summary>
        /// Extracts the User-Agent from the current HTTP context.
        /// </summary>
        protected string GetUserAgent()
        {
            try
            {
                var context = _httpContextAccessor?.HttpContext;
                return context?.Request?.Headers["User-Agent"].ToString() ?? "Unknown";
            }
            catch
            {
                return "Unknown";
            }
        }

        /// <summary>
        /// Extracts the correlation ID from the current HTTP context.
        /// </summary>
        protected string GetCorrelationId()
        {
            try
            {
                var context = _httpContextAccessor?.HttpContext;
                if (context?.Items.TryGetValue("CorrelationId", out var id) == true)
                {
                    return id?.ToString() ?? "unknown";
                }
                return "unknown";
            }
            catch
            {
                return "unknown";
            }
        }
        /// <summary>
        /// Returns the given email, or, when none was passed, the email of the signed-in user.
        /// It only does this when the signed-in user IS the actor (same id), so an event about
        /// another person never gets the wrong email.
        /// </summary>
        protected string? ResolveEmail(string? userId, string? email)
        {
            if (!string.IsNullOrWhiteSpace(email)) return email;

            try
            {
                var user = _httpContextAccessor?.HttpContext?.User;
                if (user?.Identity?.IsAuthenticated != true) return null;

                var currentId = user.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? user.FindFirst("sub")?.Value;
                if (!string.Equals(currentId, userId, StringComparison.OrdinalIgnoreCase)) return null;

                return user.FindFirst(ClaimTypes.Email)?.Value ?? user.FindFirst("email")?.Value;
            }
            catch
            {
                return null;
            }
        }


        /// <summary>
        /// Short one-way fingerprint of a token, safe to write to logs and to the database.
        /// Never log any part of the token itself.
        /// </summary>
        private static string GetTokenFingerprint(string token)
        {
            if (string.IsNullOrEmpty(token)) return "N/A";

            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
            return Convert.ToHexString(hash, 0, 6); // 12 hex characters
        }

        /// <summary>
        /// Queues an event for the SecurityAuditLogs table (the Security Audit dashboard).
        /// Never throws: security logging must not break the main operation.
        /// </summary>
        protected async Task QueueAuditLogAsync(
            string eventType,
            string severity,
            string? userId,
            string? email,
            string? description = null,
            string? metadata = null,
            string? correlationId = null,
            Guid? shipmentId = null,
            string? trackingNumber = null,
            string? shipmentEventType = null,
            string? reason = null,
            string? endpoint = null)
        {
            if (_serviceProvider == null)
            {
                System.Diagnostics.Debug.WriteLine($"⚠️ QueueAuditLogAsync: ServiceProvider is null, skipping audit queue for {eventType}");
                return;
            }

            try
            {
                var taskQueue = _serviceProvider.GetService<SecurityAuditTaskQueue>();

                if (taskQueue == null)
                {
                    System.Diagnostics.Debug.WriteLine($"⚠️ QueueAuditLogAsync: SecurityAuditTaskQueue not registered in DI, skipping background audit for {eventType}");
                    return;
                }

                await taskQueue.QueueAuditLogAsync(
                    eventType: eventType,
                    severity: severity,
                    userId: userId,
                    email: email,
                    shipmentId: shipmentId,
                    trackingNumber: trackingNumber,
                    shipmentEventType: shipmentEventType,
                    reason: reason,
                    ipAddress: GetClientIp(),
                    endpoint: endpoint,
                    description: description,
                    metadata: metadata,
                    correlationId: correlationId);

                System.Diagnostics.Debug.WriteLine($"✅ QueueAuditLogAsync: Queued {eventType} for background processing");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"❌ QueueAuditLogAsync: Error queuing {eventType}: {ex.Message}");
                _logger?.LogError(ex, "Failed to queue security event: {EventType}", eventType);
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // LOGIN EVENTS
        // ═══════════════════════════════════════════════════════════════

        public virtual void LogSuccessfulLogin(string userId, string email)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("UserId", userId))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.LoginSuccess))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                using (LogContext.PushProperty("UserAgent", GetUserAgent()))
                {
                    _logger.LogInformation("LOGIN_SUCCESS | UserId: {UserId} | Email: {Email} | IP: {IP}",
                        userId, email, GetClientIp());
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging successful login: {ex.Message}"); }
        }

        public virtual async Task LogFailedLogin(string email, string reason)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.LoginFailed))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                using (LogContext.PushProperty("FailureReason", reason))
                using (LogContext.PushProperty("UserAgent", GetUserAgent()))
                {
                    _logger.LogWarning("LOGIN_FAILED | Email: {Email} | Reason: {Reason} | IP: {IP}",
                        email, reason, GetClientIp());
                }

                await QueueAuditLogAsync(SecurityEventTypes.LoginFailed, "Warning", null, email, reason,
                    metadata: $"reason:{reason}", correlationId: GetCorrelationId());
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error logging failed login: {ex.Message}");
            }
        }

        public virtual async Task LogAccountLockout(string userId, string email, DateTimeOffset? lockoutEnd)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("UserId", userId))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.AccountLocked))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                using (LogContext.PushProperty("LockoutEnd", lockoutEnd))
                {
                    _logger.LogWarning("🔒 ACCOUNT_LOCKED | User: {Email} | UserId: {UserId} | LockedUntil: {LockoutEnd} | IP: {IP}",
                        email, userId, lockoutEnd, GetClientIp());
                }

                await QueueAuditLogAsync(SecurityEventTypes.AccountLocked, "Critical", userId, email,
                    $"Account locked until {lockoutEnd}",
                    metadata: $"lockoutEnd:{lockoutEnd}",
                    correlationId: GetCorrelationId());
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error logging account lockout: {ex.Message}");
            }
        }

        public virtual async Task LogTokenReuseDetected(string userId, string token)
        {
            try
            {
                // A fingerprint, never part of the real token. The property keeps its old name
                // so existing dashboards and queries keep working.
                var tokenPreview = GetTokenFingerprint(token);

                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("UserId", userId))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.TokenReuseDetected))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                using (LogContext.PushProperty("TokenPreview", tokenPreview))
                {
                    _logger.LogError(
                        "🚨 SECURITY_ALERT: TOKEN_REUSE_DETECTED | UserId: {UserId} | TokenPreview: {TokenPreview} | IP: {IP} | UserAgent: {UserAgent}",
                        userId, tokenPreview, GetClientIp(), GetUserAgent());
                }

                await QueueAuditLogAsync(SecurityEventTypes.TokenReuseDetected, "Critical", userId, null,
                    "Token reuse detected - possible account compromise",
                    metadata: $"tokenPreview:{tokenPreview}|userAgent:{GetUserAgent()}",
                    correlationId: GetCorrelationId());
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error logging token reuse: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // AUTHORIZATION EVENTS
        // ═══════════════════════════════════════════════════════════════

        /// <summary>
        /// A logged-in user called an endpoint their role is not allowed to use (HTTP 403).
        /// </summary>
        public virtual void LogAccessDenied(string? userId, string? email, string endpoint, string userRoles, string requiredRoles)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("UserId", userId))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.AccessDenied))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                using (LogContext.PushProperty("Endpoint", endpoint))
                {
                    _logger.LogWarning(
                        "🚫 ACCESS_DENIED | User: {Email} | UserId: {UserId} | Endpoint: {Endpoint} | UserRoles: {UserRoles} | RequiredRoles: {RequiredRoles} | IP: {IP}",
                        email, userId, endpoint, userRoles, requiredRoles, GetClientIp());
                }

                // Fire-and-forget on purpose: QueueAuditLogAsync catches every exception itself.
                _ = QueueAuditLogAsync(SecurityEventTypes.AccessDenied, "Warning", userId, email,
                    $"Access denied to {endpoint}",
                    metadata: $"userRoles:{userRoles}|requiredRoles:{requiredRoles}",
                    correlationId: GetCorrelationId(),
                    endpoint: endpoint);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging access denied: {ex.Message}"); }
        }

        /// <summary>
        /// A business rule rejected an action (for example REFUND_REJECTED). Written to security.txt
        /// and queued for the Security Audit page, so an admin can see who tried what and why it failed.
        /// </summary>
        public virtual void LogBusinessRuleRejected(string eventType, string? userId, string? email, Guid? shipmentId, string reason, string? endpoint = null)
        {
            try
            {
                email = ResolveEmail(userId, email);
                var correlationId = GetCorrelationId();
                var ip = GetClientIp();

                using (LogContext.PushProperty("CorrelationId", correlationId))
                using (LogContext.PushProperty("UserId", userId))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("EventType", eventType))
                using (LogContext.PushProperty("IpAddress", ip))
                using (LogContext.PushProperty("Endpoint", endpoint))
                using (LogContext.PushProperty("ShipmentId", shipmentId))
                using (LogContext.PushProperty("Reason", reason))
                {
                    _logger.LogWarning(
                        "⛔ {RejectedEvent} | UserId: {UserId} | ShipmentId: {ShipmentId} | Reason: {Reason} | Endpoint: {Endpoint} | IP: {IP}",
                        eventType, userId, shipmentId, reason, endpoint, ip);
                }

                // Fire-and-forget on purpose: QueueAuditLogAsync catches every exception itself.
                _ = QueueAuditLogAsync(eventType, "Warning", userId, email,
                    description: $"Action rejected by a business rule: {reason}",
                    correlationId: correlationId,
                    shipmentId: shipmentId,
                    reason: reason,
                    endpoint: endpoint);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging business rule rejection: {ex.Message}"); }
        }

        // ═══════════════════════════════════════════════════════════════
        // REGISTRATION EVENTS
        // ═══════════════════════════════════════════════════════════════

        public virtual void LogRegistrationSuccess(string userId, string email)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("UserId", userId))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.RegistrationSuccess))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                {
                    _logger.LogInformation("✅ REGISTRATION_SUCCESS | User: {Email} | UserId: {UserId} | IP: {IP}",
                        email, userId, GetClientIp());
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging registration success: {ex.Message}"); }
        }

        public virtual void LogRegistrationFailed(string email, string reason)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.RegistrationFailed))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                using (LogContext.PushProperty("FailureReason", reason))
                {
                    _logger.LogWarning("❌ REGISTRATION_FAILED | Email: {Email} | Reason: {Reason} | IP: {IP}",
                        email, reason, GetClientIp());
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging registration failed: {ex.Message}"); }
        }

        // ═══════════════════════════════════════════════════════════════
        // TOKEN EVENTS
        // ═══════════════════════════════════════════════════════════════

        public virtual void LogTokenRotation(string userId)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("UserId", userId))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.TokenRotated))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                {
                    _logger.LogDebug("🔄 TOKEN_ROTATED | UserId: {UserId} | IP: {IP}",
                        userId, GetClientIp());
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error logging token rotation: {ex.Message}");
            }
        }

        public virtual void LogAllTokensRevoked(string userId, string reason)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("UserId", userId))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.AllTokensRevoked))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                using (LogContext.PushProperty("RevocationReason", reason))
                {
                    _logger.LogWarning("🔒 ALL_TOKENS_REVOKED | UserId: {UserId} | Reason: {Reason} | IP: {IP}",
                        userId, reason, GetClientIp());
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error logging tokens revoked: {ex.Message}");
            }
        }

        public virtual void LogTokenRefreshFailed(string reason)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.TokenRefreshFailed))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                using (LogContext.PushProperty("FailureReason", reason))
                {
                    _logger.LogWarning("⚠️ TOKEN_REFRESH_FAILED | Reason: {Reason} | IP: {IP}",
                        reason, GetClientIp());
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error logging token refresh failed: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // PASSWORD EVENTS
        // Success and failure of a reset or change also go to the SecurityAuditLogs table
        // (Security Audit dashboard). The queue call is not awaited because these methods return
        // void; QueueAuditLogAsync catches every exception itself, so nothing can go unobserved.
        // ═══════════════════════════════════════════════════════════════

        public virtual void LogPasswordResetRequested(string email)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.PasswordResetRequested))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                {
                    _logger.LogInformation("🔑 PASSWORD_RESET_REQUESTED | Email: {Email} | IP: {IP}",
                        email, GetClientIp());
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging password reset requested: {ex.Message}"); }
        }

        public virtual void LogPasswordResetSuccess(string userId, string email)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("UserId", userId))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.PasswordResetSuccess))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                {
                    _logger.LogInformation("✅ PASSWORD_RESET_SUCCESS | User: {Email} | UserId: {UserId} | IP: {IP}",
                        email, userId, GetClientIp());
                }

                _ = QueueAuditLogAsync(SecurityEventTypes.PasswordResetSuccess, "Information", userId, email,
                    "Password reset with an emailed link", correlationId: GetCorrelationId());
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging password reset success: {ex.Message}"); }
        }

        public virtual void LogPasswordResetFailed(string email, string reason)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.PasswordResetFailed))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                using (LogContext.PushProperty("FailureReason", reason))
                {
                    _logger.LogWarning("❌ PASSWORD_RESET_FAILED | Email: {Email} | Reason: {Reason} | IP: {IP}",
                        email, reason, GetClientIp());
                }

                _ = QueueAuditLogAsync(SecurityEventTypes.PasswordResetFailed, "Warning", null, email, reason,
                    metadata: $"reason:{reason}", correlationId: GetCorrelationId());
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging password reset failed: {ex.Message}"); }
        }

        /// <summary>
        /// Logs a successful password change by an authenticated user.
        /// </summary>
        public virtual void LogPasswordChangeSuccess(string userId, string email)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("UserId", userId))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.PasswordChangeSuccess))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                {
                    _logger.LogInformation("✅ PASSWORD_CHANGE_SUCCESS | User: {Email} | UserId: {UserId} | IP: {IP}",
                        email, userId, GetClientIp());
                }

                _ = QueueAuditLogAsync(SecurityEventTypes.PasswordChangeSuccess, "Information", userId, email,
                    "Password changed by the account owner", correlationId: GetCorrelationId());
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging password change success: {ex.Message}"); }
        }

        /// <summary>
        /// Logs a failed password change attempt.
        /// </summary>
        public virtual void LogPasswordChangeFailed(string email, string reason)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.PasswordChangeFailed))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                using (LogContext.PushProperty("FailureReason", reason))
                {
                    _logger.LogWarning("❌ PASSWORD_CHANGE_FAILED | Email: {Email} | Reason: {Reason} | IP: {IP}",
                        email, reason, GetClientIp());
                }

                _ = QueueAuditLogAsync(SecurityEventTypes.PasswordChangeFailed, "Warning", null, email, reason,
                    metadata: $"reason:{reason}", correlationId: GetCorrelationId());
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging password change failed: {ex.Message}"); }
        }

        // ═══════════════════════════════════════════════════════════════
        // EMAIL CONFIRMATION EVENTS
        // ═══════════════════════════════════════════════════════════════

        public virtual void LogEmailConfirmationSent(string email)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.EmailConfirmationSent))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                {
                    _logger.LogInformation("📧 EMAIL_CONFIRMATION_SENT | Email: {Email} | IP: {IP}",
                        email, GetClientIp());
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging email confirmation sent: {ex.Message}"); }
        }

        public virtual void LogEmailConfirmed(string userId, string email)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("UserId", userId))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.EmailConfirmed))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                {
                    _logger.LogInformation("✅ EMAIL_CONFIRMED | User: {Email} | UserId: {UserId} | IP: {IP}",
                        email, userId, GetClientIp());
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging email confirmed: {ex.Message}"); }
        }

        /// <summary>
        /// Logs a failed email confirmation attempt.
        /// </summary>
        public virtual void LogEmailConfirmationFailed(string userId, string reason)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("UserId", userId))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.EmailConfirmationFailed))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                using (LogContext.PushProperty("FailureReason", reason))
                {
                    _logger.LogWarning("❌ EMAIL_CONFIRMATION_FAILED | UserId: {UserId} | Reason: {Reason} | IP: {IP}",
                        userId, reason, GetClientIp());
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging email confirmation failed: {ex.Message}"); }
        }

        // ═══════════════════════════════════════════════════════════════
        // LOGOUT EVENTS
        // ═══════════════════════════════════════════════════════════════

        public virtual void LogLogout(string userId)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("UserId", userId))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.Logout))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                {
                    _logger.LogInformation("🔓 LOGOUT | UserId: {UserId} | IP: {IP}", userId, GetClientIp());
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error logging logout: {ex.Message}");
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // ACCOUNT REACTIVATION EVENTS
        // ═══════════════════════════════════════════════════════════════

        public virtual void LogReactivationCodeSent(string userId, string email)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("UserId", userId))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.ReactivationCodeSent))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                {
                    _logger.LogInformation("📧 REACTIVATION_CODE_SENT | User: {Email} | UserId: {UserId} | IP: {IP}",
                        email, userId, GetClientIp());
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging reactivation code sent: {ex.Message}"); }
        }

        public virtual void LogReactivationCodeFailed(string email, string reason)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.ReactivationCodeFailed))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                using (LogContext.PushProperty("FailureReason", reason))
                {
                    _logger.LogWarning("❌ REACTIVATION_CODE_FAILED | Email: {Email} | Reason: {Reason} | IP: {IP}",
                        email, reason, GetClientIp());
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging reactivation code failed: {ex.Message}"); }
        }

        public virtual void LogAccountReactivated(string userId, string email, string initiatedBy)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
                using (LogContext.PushProperty("UserId", userId))
                using (LogContext.PushProperty("Email", email))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.AccountReactivated))
                using (LogContext.PushProperty("IpAddress", GetClientIp()))
                {
                    _logger.LogInformation("✅ ACCOUNT_REACTIVATED | User: {Email} | UserId: {UserId} | By: {InitiatedBy} | IP: {IP}",
                        email, userId, initiatedBy, GetClientIp());
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging account reactivated: {ex.Message}"); }
        }

        // ═══════════════════════════════════════════════════════════════
        // SHIPMENT AUDIT EVENTS
        // ═══════════════════════════════════════════════════════════════

        public virtual async Task LogShipmentStatusChanged(
            Guid shipmentId,
            string status,
            string userId,
            string? trackingNumber = null,
            string? reason = null,
            string? carrierId = null,
            string severity = "Information")
        {
            try
            {
                var correlationId = GetCorrelationId();
                var ip = GetClientIp();
                var userAgent = GetUserAgent();

                var eventType = SecurityEventTypes.ForShipmentStatus(status);

                // Reason and CarrierId are always pushed (null when missing). The old nested
                // "if (reason) using ... if (carrierId) using ..." only wrote the log line
                // when BOTH values were present, so most status changes were never logged.
                using (LogContext.PushProperty("CorrelationId", correlationId))
                using (LogContext.PushProperty("UserId", userId))
                using (LogContext.PushProperty("ShipmentId", shipmentId))
                using (LogContext.PushProperty("TrackingNumber", trackingNumber))
                using (LogContext.PushProperty("ShipmentEventType", status))
                using (LogContext.PushProperty("EventType", eventType))
                using (LogContext.PushProperty("IpAddress", ip))
                using (LogContext.PushProperty("UserAgent", userAgent))
                using (LogContext.PushProperty("Reason", reason))
                using (LogContext.PushProperty("CarrierId", carrierId))
                {
                    _logger.LogInformation(
                        "Shipment status changed. ShipmentId={ShipmentId}, Tracking={TrackingNumber}, " +
                        "Status={Status}, UserId={UserId}, Reason={Reason}",
                        shipmentId,
                        trackingNumber,
                        status,
                        userId,
                        reason ?? "N/A");
                }

                await QueueAuditLogAsync(
                    eventType: eventType,
                    severity: severity,
                    userId: userId,
                    email: ResolveEmail(userId, null),
                    shipmentId: shipmentId,
                    trackingNumber: trackingNumber,
                    shipmentEventType: status,
                    reason: reason,
                    description: GetShipmentDescription(status),
                    metadata: $"carrierId:{carrierId}|userAgent:{userAgent}",
                    correlationId: correlationId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to log shipment status change for shipment {ShipmentId}",
                    shipmentId);
            }
        }

        private static string GetShipmentDescription(string status)
        {
            return status switch
            {
                "Created" => "Shipment created.",
                "Updated" => "Shipment details edited or updated.",
                "Approved" => "Shipment approved.",
                "ReadyForShipping" => "Shipment marked ready for shipping.",
                "Shipped" => "Shipment handed over to carrier.",
                "Delivered" => "Shipment delivered to recipient.",
                "Returned" => "Shipment returned by customer or carrier.",
                "Refunded" => "Shipment refund processed.",
                "Cancelled" => "Shipment cancelled.",
                "Deleted" => "Shipment deleted.",
                _ => $"Shipment status changed to {status}"
            };
        }

        // ═══════════════════════════════════════════════════════════════
        // SECURITY EXCEPTIONS
        // ═══════════════════════════════════════════════════════════════

        public virtual void LogSecurityException(
            string correlationId,
            Exception exception,
            string? userId,
            string? email,
            string? ipAddress,
            string? path)
        {
            try
            {
                using (LogContext.PushProperty("CorrelationId", correlationId))
                using (LogContext.PushProperty("UserId", userId ?? "unknown"))
                using (LogContext.PushProperty("Email", email ?? "unknown"))
                using (LogContext.PushProperty("IpAddress", ipAddress ?? "unknown"))
                using (LogContext.PushProperty("Path", path ?? "unknown"))
                using (LogContext.PushProperty("EventType", SecurityEventTypes.SecurityException))
                {
                    _logger.LogError(
                        exception,
                        "SECURITY_EXCEPTION | Path={Path} | User={UserId} | Email={Email} | IP={IpAddress} | CorrelationId={CorrelationId} | Message={Message}",
                        path,
                        userId,
                        email,
                        ipAddress,
                        correlationId,
                        exception.Message);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error logging security exception: {ex.Message}");
            }
        }
    }
}






























//using Business.Constants;
//using Business.Contracts.Logging;
//using Microsoft.AspNetCore.Http;
//using Microsoft.Extensions.DependencyInjection;
//using Microsoft.Extensions.Logging;
//using Serilog.Context;
//using System.Security.Cryptography;
//using System.Text;

//namespace Business.Services.Logging.SecurityLogger
//{
//    /// <summary>
//    /// Abstract base class for centralized security event logging.
//    /// Consolidates security event logging logic for WebApi and UI projects.
//    ///
//    /// Provides:
//    /// - Login/Registration events
//    /// - Token lifecycle events
//    /// - Password management events
//    /// - Email confirmation events
//    /// - Logout/Account management events
//    /// - IP address and User-Agent enrichment
//    /// - Correlation ID integration
//    ///
//    /// Event type names come from SecurityEventTypes, the same list the log filters use.
//    /// </summary>
//    public abstract class SecurityEventLoggerBase : ISecurityEventLogger
//    {
//        protected readonly ILogger<SecurityEventLoggerBase> _logger;
//        protected readonly IHttpContextAccessor? _httpContextAccessor;
//        protected readonly IServiceProvider? _serviceProvider;

//        protected SecurityEventLoggerBase(ILogger<SecurityEventLoggerBase> logger,
//            IHttpContextAccessor? httpContextAccessor = null,
//            IServiceProvider? serviceProvider = null)
//        {
//            _logger = logger;
//            _httpContextAccessor = httpContextAccessor;
//            _serviceProvider = serviceProvider;
//        }

//        /// <summary>
//        /// Extracts the client IP address from the current HTTP context.
//        /// </summary>
//        protected string GetClientIp()
//        {
//            try
//            {
//                var context = _httpContextAccessor?.HttpContext;
//                return context?.Connection?.RemoteIpAddress?.ToString() ?? "Unknown";
//            }
//            catch
//            {
//                return "Unknown";
//            }
//        }

//        /// <summary>
//        /// Extracts the User-Agent from the current HTTP context.
//        /// </summary>
//        protected string GetUserAgent()
//        {
//            try
//            {
//                var context = _httpContextAccessor?.HttpContext;
//                return context?.Request?.Headers["User-Agent"].ToString() ?? "Unknown";
//            }
//            catch
//            {
//                return "Unknown";
//            }
//        }

//        /// <summary>
//        /// Extracts the correlation ID from the current HTTP context.
//        /// </summary>
//        protected string GetCorrelationId()
//        {
//            try
//            {
//                var context = _httpContextAccessor?.HttpContext;
//                if (context?.Items.TryGetValue("CorrelationId", out var id) == true)
//                {
//                    return id?.ToString() ?? "unknown";
//                }
//                return "unknown";
//            }
//            catch
//            {
//                return "unknown";
//            }
//        }

//        /// <summary>
//        /// Short one-way fingerprint of a token, safe to write to logs and to the database.
//        /// Never log any part of the token itself.
//        /// </summary>
//        private static string GetTokenFingerprint(string token)
//        {
//            if (string.IsNullOrEmpty(token)) return "N/A";

//            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
//            return Convert.ToHexString(hash, 0, 6); // 12 hex characters
//        }

//        /// <summary>
//        /// Queues an event for the SecurityAuditLogs table (the Security Audit dashboard).
//        /// Never throws: security logging must not break the main operation.
//        /// </summary>
//        protected async Task QueueAuditLogAsync(
//            string eventType,
//            string severity,
//            string? userId,
//            string? email,
//            string? description = null,
//            string? metadata = null,
//            string? correlationId = null,
//            Guid? shipmentId = null,
//            string? trackingNumber = null,
//            string? shipmentEventType = null,
//            string? reason = null)
//        {
//            if (_serviceProvider == null)
//            {
//                System.Diagnostics.Debug.WriteLine($"⚠️ QueueAuditLogAsync: ServiceProvider is null, skipping audit queue for {eventType}");
//                return;
//            }

//            try
//            {
//                var taskQueue = _serviceProvider.GetService<SecurityAuditTaskQueue>();

//                if (taskQueue == null)
//                {
//                    System.Diagnostics.Debug.WriteLine($"⚠️ QueueAuditLogAsync: SecurityAuditTaskQueue not registered in DI, skipping background audit for {eventType}");
//                    return;
//                }

//                await taskQueue.QueueAuditLogAsync(
//                    eventType: eventType,
//                    severity: severity,
//                    userId: userId,
//                    email: email,
//                    shipmentId: shipmentId,
//                    trackingNumber: trackingNumber,
//                    shipmentEventType: shipmentEventType,
//                    reason: reason,
//                    ipAddress: GetClientIp(),
//                    endpoint: null,
//                    description: description,
//                    metadata: metadata,
//                    correlationId: correlationId);

//                System.Diagnostics.Debug.WriteLine($"✅ QueueAuditLogAsync: Queued {eventType} for background processing");
//            }
//            catch (Exception ex)
//            {
//                System.Diagnostics.Debug.WriteLine($"❌ QueueAuditLogAsync: Error queuing {eventType}: {ex.Message}");
//                _logger?.LogError(ex, "Failed to queue security event: {EventType}", eventType);
//            }
//        }

//        // ═══════════════════════════════════════════════════════════════
//        // LOGIN EVENTS
//        // ═══════════════════════════════════════════════════════════════

//        public virtual void LogSuccessfulLogin(string userId, string email)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("UserId", userId))
//                using (LogContext.PushProperty("Email", email))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.LoginSuccess))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                using (LogContext.PushProperty("UserAgent", GetUserAgent()))
//                {
//                    _logger.LogInformation("LOGIN_SUCCESS | UserId: {UserId} | Email: {Email} | IP: {IP}",
//                        userId, email, GetClientIp());
//                }
//            }
//            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging successful login: {ex.Message}"); }
//        }

//        public virtual async Task LogFailedLogin(string email, string reason)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("Email", email))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.LoginFailed))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                using (LogContext.PushProperty("FailureReason", reason))
//                using (LogContext.PushProperty("UserAgent", GetUserAgent()))
//                {
//                    _logger.LogWarning("LOGIN_FAILED | Email: {Email} | Reason: {Reason} | IP: {IP}",
//                        email, reason, GetClientIp());
//                }

//                await QueueAuditLogAsync(SecurityEventTypes.LoginFailed, "Warning", null, email, reason,
//                    metadata: $"reason:{reason}", correlationId: GetCorrelationId());
//            }
//            catch (Exception ex)
//            {
//                System.Diagnostics.Debug.WriteLine($"Error logging failed login: {ex.Message}");
//            }
//        }

//        public virtual async Task LogAccountLockout(string userId, string email, DateTimeOffset? lockoutEnd)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("UserId", userId))
//                using (LogContext.PushProperty("Email", email))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.AccountLocked))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                using (LogContext.PushProperty("LockoutEnd", lockoutEnd))
//                {
//                    _logger.LogWarning("🔒 ACCOUNT_LOCKED | User: {Email} | UserId: {UserId} | LockedUntil: {LockoutEnd} | IP: {IP}",
//                        email, userId, lockoutEnd, GetClientIp());
//                }

//                await QueueAuditLogAsync(SecurityEventTypes.AccountLocked, "Critical", userId, email,
//                    $"Account locked until {lockoutEnd}",
//                    metadata: $"lockoutEnd:{lockoutEnd}",
//                    correlationId: GetCorrelationId());
//            }
//            catch (Exception ex)
//            {
//                System.Diagnostics.Debug.WriteLine($"Error logging account lockout: {ex.Message}");
//            }
//        }

//        public virtual async Task LogTokenReuseDetected(string userId, string token)
//        {
//            try
//            {
//                // A fingerprint, never part of the real token. The property keeps its old name
//                // so existing dashboards and queries keep working.
//                var tokenPreview = GetTokenFingerprint(token);

//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("UserId", userId))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.TokenReuseDetected))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                using (LogContext.PushProperty("TokenPreview", tokenPreview))
//                {
//                    _logger.LogError(
//                        "🚨 SECURITY_ALERT: TOKEN_REUSE_DETECTED | UserId: {UserId} | TokenPreview: {TokenPreview} | IP: {IP} | UserAgent: {UserAgent}",
//                        userId, tokenPreview, GetClientIp(), GetUserAgent());
//                }

//                await QueueAuditLogAsync(SecurityEventTypes.TokenReuseDetected, "Critical", userId, null,
//                    "Token reuse detected - possible account compromise",
//                    metadata: $"tokenPreview:{tokenPreview}|userAgent:{GetUserAgent()}",
//                    correlationId: GetCorrelationId());
//            }
//            catch (Exception ex)
//            {
//                System.Diagnostics.Debug.WriteLine($"Error logging token reuse: {ex.Message}");
//            }
//        }

//        // ═══════════════════════════════════════════════════════════════
//        // REGISTRATION EVENTS
//        // ═══════════════════════════════════════════════════════════════

//        public virtual void LogRegistrationSuccess(string userId, string email)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("UserId", userId))
//                using (LogContext.PushProperty("Email", email))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.RegistrationSuccess))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                {
//                    _logger.LogInformation("✅ REGISTRATION_SUCCESS | User: {Email} | UserId: {UserId} | IP: {IP}",
//                        email, userId, GetClientIp());
//                }
//            }
//            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging registration success: {ex.Message}"); }
//        }

//        public virtual void LogRegistrationFailed(string email, string reason)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("Email", email))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.RegistrationFailed))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                using (LogContext.PushProperty("FailureReason", reason))
//                {
//                    _logger.LogWarning("❌ REGISTRATION_FAILED | Email: {Email} | Reason: {Reason} | IP: {IP}",
//                        email, reason, GetClientIp());
//                }
//            }
//            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging registration failed: {ex.Message}"); }
//        }

//        // ═══════════════════════════════════════════════════════════════
//        // TOKEN EVENTS
//        // ═══════════════════════════════════════════════════════════════

//        public virtual void LogTokenRotation(string userId)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("UserId", userId))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.TokenRotated))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                {
//                    _logger.LogDebug("🔄 TOKEN_ROTATED | UserId: {UserId} | IP: {IP}",
//                        userId, GetClientIp());
//                }
//            }
//            catch (Exception ex)
//            {
//                System.Diagnostics.Debug.WriteLine($"Error logging token rotation: {ex.Message}");
//            }
//        }

//        public virtual void LogAllTokensRevoked(string userId, string reason)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("UserId", userId))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.AllTokensRevoked))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                using (LogContext.PushProperty("RevocationReason", reason))
//                {
//                    _logger.LogWarning("🔒 ALL_TOKENS_REVOKED | UserId: {UserId} | Reason: {Reason} | IP: {IP}",
//                        userId, reason, GetClientIp());
//                }
//            }
//            catch (Exception ex)
//            {
//                System.Diagnostics.Debug.WriteLine($"Error logging tokens revoked: {ex.Message}");
//            }
//        }

//        public virtual void LogTokenRefreshFailed(string reason)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.TokenRefreshFailed))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                using (LogContext.PushProperty("FailureReason", reason))
//                {
//                    _logger.LogWarning("⚠️ TOKEN_REFRESH_FAILED | Reason: {Reason} | IP: {IP}",
//                        reason, GetClientIp());
//                }
//            }
//            catch (Exception ex)
//            {
//                System.Diagnostics.Debug.WriteLine($"Error logging token refresh failed: {ex.Message}");
//            }
//        }

//        // ═══════════════════════════════════════════════════════════════
//        // PASSWORD EVENTS
//        // Success and failure of a reset or change also go to the SecurityAuditLogs table
//        // (Security Audit dashboard). The queue call is not awaited because these methods return
//        // void; QueueAuditLogAsync catches every exception itself, so nothing can go unobserved.
//        // ═══════════════════════════════════════════════════════════════

//        public virtual void LogPasswordResetRequested(string email)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("Email", email))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.PasswordResetRequested))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                {
//                    _logger.LogInformation("🔑 PASSWORD_RESET_REQUESTED | Email: {Email} | IP: {IP}",
//                        email, GetClientIp());
//                }
//            }
//            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging password reset requested: {ex.Message}"); }
//        }

//        public virtual void LogPasswordResetSuccess(string userId, string email)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("UserId", userId))
//                using (LogContext.PushProperty("Email", email))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.PasswordResetSuccess))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                {
//                    _logger.LogInformation("✅ PASSWORD_RESET_SUCCESS | User: {Email} | UserId: {UserId} | IP: {IP}",
//                        email, userId, GetClientIp());
//                }

//                _ = QueueAuditLogAsync(SecurityEventTypes.PasswordResetSuccess, "Information", userId, email,
//                    "Password reset with an emailed link", correlationId: GetCorrelationId());
//            }
//            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging password reset success: {ex.Message}"); }
//        }

//        public virtual void LogPasswordResetFailed(string email, string reason)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("Email", email))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.PasswordResetFailed))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                using (LogContext.PushProperty("FailureReason", reason))
//                {
//                    _logger.LogWarning("❌ PASSWORD_RESET_FAILED | Email: {Email} | Reason: {Reason} | IP: {IP}",
//                        email, reason, GetClientIp());
//                }

//                _ = QueueAuditLogAsync(SecurityEventTypes.PasswordResetFailed, "Warning", null, email, reason,
//                    metadata: $"reason:{reason}", correlationId: GetCorrelationId());
//            }
//            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging password reset failed: {ex.Message}"); }
//        }

//        /// <summary>
//        /// Logs a successful password change by an authenticated user.
//        /// </summary>
//        public virtual void LogPasswordChangeSuccess(string userId, string email)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("UserId", userId))
//                using (LogContext.PushProperty("Email", email))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.PasswordChangeSuccess))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                {
//                    _logger.LogInformation("✅ PASSWORD_CHANGE_SUCCESS | User: {Email} | UserId: {UserId} | IP: {IP}",
//                        email, userId, GetClientIp());
//                }

//                _ = QueueAuditLogAsync(SecurityEventTypes.PasswordChangeSuccess, "Information", userId, email,
//                    "Password changed by the account owner", correlationId: GetCorrelationId());
//            }
//            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging password change success: {ex.Message}"); }
//        }

//        /// <summary>
//        /// Logs a failed password change attempt.
//        /// </summary>
//        public virtual void LogPasswordChangeFailed(string email, string reason)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("Email", email))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.PasswordChangeFailed))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                using (LogContext.PushProperty("FailureReason", reason))
//                {
//                    _logger.LogWarning("❌ PASSWORD_CHANGE_FAILED | Email: {Email} | Reason: {Reason} | IP: {IP}",
//                        email, reason, GetClientIp());
//                }

//                _ = QueueAuditLogAsync(SecurityEventTypes.PasswordChangeFailed, "Warning", null, email, reason,
//                    metadata: $"reason:{reason}", correlationId: GetCorrelationId());
//            }
//            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging password change failed: {ex.Message}"); }
//        }

//        // ═══════════════════════════════════════════════════════════════
//        // EMAIL CONFIRMATION EVENTS
//        // ═══════════════════════════════════════════════════════════════

//        public virtual void LogEmailConfirmationSent(string email)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("Email", email))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.EmailConfirmationSent))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                {
//                    _logger.LogInformation("📧 EMAIL_CONFIRMATION_SENT | Email: {Email} | IP: {IP}",
//                        email, GetClientIp());
//                }
//            }
//            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging email confirmation sent: {ex.Message}"); }
//        }

//        public virtual void LogEmailConfirmed(string userId, string email)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("UserId", userId))
//                using (LogContext.PushProperty("Email", email))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.EmailConfirmed))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                {
//                    _logger.LogInformation("✅ EMAIL_CONFIRMED | User: {Email} | UserId: {UserId} | IP: {IP}",
//                        email, userId, GetClientIp());
//                }
//            }
//            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging email confirmed: {ex.Message}"); }
//        }

//        /// <summary>
//        /// Logs a failed email confirmation attempt.
//        /// </summary>
//        public virtual void LogEmailConfirmationFailed(string userId, string reason)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("UserId", userId))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.EmailConfirmationFailed))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                using (LogContext.PushProperty("FailureReason", reason))
//                {
//                    _logger.LogWarning("❌ EMAIL_CONFIRMATION_FAILED | UserId: {UserId} | Reason: {Reason} | IP: {IP}",
//                        userId, reason, GetClientIp());
//                }
//            }
//            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging email confirmation failed: {ex.Message}"); }
//        }

//        // ═══════════════════════════════════════════════════════════════
//        // LOGOUT EVENTS
//        // ═══════════════════════════════════════════════════════════════

//        public virtual void LogLogout(string userId)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("UserId", userId))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.Logout))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                {
//                    _logger.LogInformation("🔓 LOGOUT | UserId: {UserId} | IP: {IP}", userId, GetClientIp());
//                }
//            }
//            catch (Exception ex)
//            {
//                System.Diagnostics.Debug.WriteLine($"Error logging logout: {ex.Message}");
//            }
//        }

//        // ═══════════════════════════════════════════════════════════════
//        // ACCOUNT REACTIVATION EVENTS
//        // ═══════════════════════════════════════════════════════════════

//        public virtual void LogReactivationCodeSent(string userId, string email)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("UserId", userId))
//                using (LogContext.PushProperty("Email", email))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.ReactivationCodeSent))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                {
//                    _logger.LogInformation("📧 REACTIVATION_CODE_SENT | User: {Email} | UserId: {UserId} | IP: {IP}",
//                        email, userId, GetClientIp());
//                }
//            }
//            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging reactivation code sent: {ex.Message}"); }
//        }

//        public virtual void LogReactivationCodeFailed(string email, string reason)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("Email", email))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.ReactivationCodeFailed))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                using (LogContext.PushProperty("FailureReason", reason))
//                {
//                    _logger.LogWarning("❌ REACTIVATION_CODE_FAILED | Email: {Email} | Reason: {Reason} | IP: {IP}",
//                        email, reason, GetClientIp());
//                }
//            }
//            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging reactivation code failed: {ex.Message}"); }
//        }

//        public virtual void LogAccountReactivated(string userId, string email, string initiatedBy)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", GetCorrelationId()))
//                using (LogContext.PushProperty("UserId", userId))
//                using (LogContext.PushProperty("Email", email))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.AccountReactivated))
//                using (LogContext.PushProperty("IpAddress", GetClientIp()))
//                {
//                    _logger.LogInformation("✅ ACCOUNT_REACTIVATED | User: {Email} | UserId: {UserId} | By: {InitiatedBy} | IP: {IP}",
//                        email, userId, initiatedBy, GetClientIp());
//                }
//            }
//            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Error logging account reactivated: {ex.Message}"); }
//        }

//        // ═══════════════════════════════════════════════════════════════
//        // SHIPMENT AUDIT EVENTS
//        // ═══════════════════════════════════════════════════════════════

//        public virtual async Task LogShipmentStatusChanged(
//            Guid shipmentId,
//            string status,
//            string userId,
//            string? trackingNumber = null,
//            string? reason = null,
//            string? carrierId = null,
//            string severity = "Information")
//        {
//            try
//            {
//                var correlationId = GetCorrelationId();
//                var ip = GetClientIp();
//                var userAgent = GetUserAgent();

//                var eventType = SecurityEventTypes.ForShipmentStatus(status);

//                // Reason and CarrierId are always pushed (null when missing). The old nested
//                // "if (reason) using ... if (carrierId) using ..." only wrote the log line
//                // when BOTH values were present, so most status changes were never logged.
//                using (LogContext.PushProperty("CorrelationId", correlationId))
//                using (LogContext.PushProperty("UserId", userId))
//                using (LogContext.PushProperty("ShipmentId", shipmentId))
//                using (LogContext.PushProperty("TrackingNumber", trackingNumber))
//                using (LogContext.PushProperty("ShipmentEventType", status))
//                using (LogContext.PushProperty("EventType", eventType))
//                using (LogContext.PushProperty("IpAddress", ip))
//                using (LogContext.PushProperty("UserAgent", userAgent))
//                using (LogContext.PushProperty("Reason", reason))
//                using (LogContext.PushProperty("CarrierId", carrierId))
//                {
//                    _logger.LogInformation(
//                        "Shipment status changed. ShipmentId={ShipmentId}, Tracking={TrackingNumber}, " +
//                        "Status={Status}, UserId={UserId}, Reason={Reason}",
//                        shipmentId,
//                        trackingNumber,
//                        status,
//                        userId,
//                        reason ?? "N/A");
//                }

//                await QueueAuditLogAsync(
//                    eventType: eventType,
//                    severity: severity,
//                    userId: userId,
//                    email: null,
//                    shipmentId: shipmentId,
//                    trackingNumber: trackingNumber,
//                    shipmentEventType: status,
//                    reason: reason,
//                    description: GetShipmentDescription(status),
//                    metadata: $"carrierId:{carrierId}|userAgent:{userAgent}",
//                    correlationId: correlationId);
//            }
//            catch (Exception ex)
//            {
//                _logger.LogError(ex,
//                    "Failed to log shipment status change for shipment {ShipmentId}",
//                    shipmentId);
//            }
//        }

//        private static string GetShipmentDescription(string status)
//        {
//            return status switch
//            {
//                "Created" => "Shipment created.",
//                "Updated" => "Shipment details edited or updated.",
//                "Approved" => "Shipment approved.",
//                "ReadyForShipping" => "Shipment marked ready for shipping.",
//                "Shipped" => "Shipment handed over to carrier.",
//                "Delivered" => "Shipment delivered to recipient.",
//                "Returned" => "Shipment returned by customer or carrier.",
//                "Refunded" => "Shipment refund processed.",
//                "Cancelled" => "Shipment cancelled.",
//                "Deleted" => "Shipment deleted.",
//                _ => $"Shipment status changed to {status}"
//            };
//        }

//        // ═══════════════════════════════════════════════════════════════
//        // SECURITY EXCEPTIONS
//        // ═══════════════════════════════════════════════════════════════

//        public virtual void LogSecurityException(
//            string correlationId,
//            Exception exception,
//            string? userId,
//            string? email,
//            string? ipAddress,
//            string? path)
//        {
//            try
//            {
//                using (LogContext.PushProperty("CorrelationId", correlationId))
//                using (LogContext.PushProperty("UserId", userId ?? "unknown"))
//                using (LogContext.PushProperty("Email", email ?? "unknown"))
//                using (LogContext.PushProperty("IpAddress", ipAddress ?? "unknown"))
//                using (LogContext.PushProperty("Path", path ?? "unknown"))
//                using (LogContext.PushProperty("EventType", SecurityEventTypes.SecurityException))
//                {
//                    _logger.LogError(
//                        exception,
//                        "SECURITY_EXCEPTION | Path={Path} | User={UserId} | Email={Email} | IP={IpAddress} | CorrelationId={CorrelationId} | Message={Message}",
//                        path,
//                        userId,
//                        email,
//                        ipAddress,
//                        correlationId,
//                        exception.Message);
//                }
//            }
//            catch (Exception ex)
//            {
//                System.Diagnostics.Debug.WriteLine($"Error logging security exception: {ex.Message}");
//            }
//        }
//    }
//}

