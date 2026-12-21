using Business.Constants;
using Business.Contracts;
using Business.Contracts.Logging;
using Business.DTOS;
using Business.Services.Logging;
using Domains;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore.Migrations;
using System.Security.Claims;
using WebApi.Models;
using WebApi.Services;

namespace WebApi.Controllers
{
    /// <summary>
    /// API controller handling JWT token-based authentication endpoints.
    /// Works together with the UI project's cookie-based authentication.
    ///
    /// AUTHENTICATION FLOW:
    /// 1. User submits login via UI (AccountController)
    /// 2. UI calls this controller's /api/auth/login endpoint
    /// 3. UserService validates credentials; this controller issues a JWT access token + refresh token
    /// 4. UI stores the access token in its cookie claims and the refresh token in an HttpOnly cookie
    /// 5. API calls from the UI carry the access token in the Authorization header
    /// 6. When the access token expires, UI calls /api/auth/refresh-access-token
    ///
    /// ENDPOINTS:
    /// - POST /api/auth/register: Create new user account
    /// - POST /api/auth/login: Validate credentials and issue JWT tokens
    /// - POST /api/auth/refresh-access-token: Issue a new access token (rotates the refresh token)
    /// - POST /api/auth/logout: Revoke the user's refresh tokens
    /// - POST /api/auth/forgot-password: Generate and email a password reset token
    /// - POST /api/auth/reset-password: Reset password using the emailed token
    /// - GET  /api/auth/confirm-email: Confirm user email address
    ///
    /// SECURITY FEATURES:
    /// - Rate limiting on auth endpoints
    /// - Account lockout after failed login attempts
    /// - Refresh token rotation with reuse detection
    /// - Current roles and account state re-checked on every refresh
    /// - Security event logging for auditing
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    public class AuthController : ControllerBase
    {
        private const string RefreshCookieName = "RefreshToken";

        private readonly IRefreshToken _refreshTokenService;
        private readonly IWebApiUserService _userService;
        private readonly TokenService _tokenService;
        private readonly IRefreshTokenRetriver _refreshTokenRetriver;
        private readonly ILogger<AuthController> _logger;
        private readonly ISecurityEventLogger _securityLogger;
        private readonly IEmailSender _emailSender;
        private readonly IConfiguration _configuration;

        public AuthController(
            IRefreshToken refreshTokenService,
            IWebApiUserService userService,
            TokenService tokenService,
            ILogger<AuthController> logger,
            IRefreshTokenRetriver refreshTokenRetriver,
            ISecurityEventLogger securityLogger,
            IEmailSender emailSender,
            IConfiguration configuration)
        {
            _refreshTokenService = refreshTokenService;
            _userService = userService;
            _tokenService = tokenService;
            _refreshTokenRetriver = refreshTokenRetriver;
            _logger = logger;
            _securityLogger = securityLogger;
            _emailSender = emailSender;
            _configuration = configuration;
        }

        private int RefreshTokenDays =>
            _configuration.GetValue("JwtSettings:RefreshTokenExpirationDays", 7);

        // ═══════════════════════════════════════════════════════════════
        // Register
        // ═══════════════════════════════════════════════════════════════

        [HttpPost("register")]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> Register([FromBody] UserDto userDto)
        {
            try
            {
                //var uiBaseUrl = _configuration["ClientApp:BaseUrl"] ?? "https://localhost:7065";
                var uiBaseUrl = _configuration["ClientApp:BaseUrl"]!;
                // UserService handles validation, user creation, role assignment,
                // confirmation email and security logging
                var result = await _userService.RegisterAsync(userDto, _emailSender, uiBaseUrl);
              

                if (!result.Success)
                {
                    return BadRequest(ApiResponse<object>.FailureResponse(
                        message: "Registration failed",
                        errors: result.Errors.Select(e => new Error("VALIDATION_ERROR", e)).ToList()));
                }

                return Ok(ApiResponse<object>.SuccessResponse(
                    data: null,
                    message: result.Errors?.FirstOrDefault() ?? "User registered successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error in Register for {Email}", userDto.Email);
                return InternalError();
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // Login
        // ═══════════════════════════════════════════════════════════════

        [HttpPost("login")]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> LoginAsync([FromBody] LoginDto loginDto)
        {
            try
            {
                var userResult = await _userService.LoginAsync(loginDto);
                if (!userResult.Success)
                {
                    var code = userResult.EmailNotConfirmed ? "EMAIL_NOT_CONFIRMED" : "INVALID_CREDENTIALS";
                    return Unauthorized(ApiResponse<object>.FailureResponse(
                        message: userResult.EmailNotConfirmed ? "Email not confirmed" : "Invalid credentials",
                        errors: userResult.Errors.Select(e => new Error(code, e)).ToList()));
                }
             

                // Claims carry the CURRENT roles from the database
                var (claims, user) = await _userService.GetClaimsAsync(loginDto.Email);



                var accessToken = _tokenService.GenerateAccessToken(claims);
                var refreshToken = _tokenService.GenerateRefreshToken();

                //var expires = DateTime.UtcNow.AddDays(RefreshTokenDays);

                //// Revokes the user's previous active refresh tokens and stores the new one
                //await _refreshTokenService.RefreshToken(new RefreshTokenDto
                //{
                //    Token = refreshToken,
                //    UserId = user.Id.ToString(),
                //    Expires = expires,
                //    CurrentState = 1
                //});

                //SetRefreshTokenCookie(refreshToken, expires);

                //return Ok(new LoginResponse
                //{
                //    AccessToken = accessToken,
                //    RefreshToken = refreshToken
                //});

                //var accessToken = _tokenService.GenerateAccessToken(claims);

                // The service creates the token, stores only its hash, and hands back the real token once
                var refresh = await _refreshTokenService.IssueRefreshTokenAsync(user.Id.ToString(), daysValid: RefreshTokenDays);

                SetRefreshTokenCookie(refresh.Token, refresh.Expires);

                return Ok(new LoginResponse
                {
                    AccessToken = accessToken,
                    RefreshToken = refresh.Token      // the UI still needs this to set its own cookie
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error in API login for {Email}", loginDto.Email);
                return InternalError();
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // Refresh access token
        // ═══════════════════════════════════════════════════════════════

        [HttpPost("refresh-access-token")]
        [EnableRateLimiting("token-refresh")]
        public async Task<IActionResult> RefreshAccessToken()
        {
            try
            {
                // Step 1: cookie present?
                if (!Request.Cookies.TryGetValue(RefreshCookieName, out var refreshToken))
                {
                    _securityLogger.LogTokenRefreshFailed("No refresh token in cookie");
                    return UnauthorizedError("No refresh token found", "NO_REFRESH_TOKEN", "Refresh token cookie is missing");
                }

                // Step 2: known token?
                var storedToken = await _refreshTokenRetriver.GetByToken(refreshToken);
                if (storedToken == null)
                {
                    _securityLogger.LogTokenRefreshFailed("Invalid or unknown refresh token");
                    return UnauthorizedError("Invalid refresh token", "INVALID_REFRESH_TOKEN", "Token not found");
                }

                // Step 3: revoked?
                if (storedToken.CurrentState == 2)
                {
                    // Only a token that was already ROTATED and is now replayed signals possible theft.
                    // Tokens revoked for other reasons (new login elsewhere, logout, locked account,
                    // password reset) simply mean the session is over.
                    if (storedToken.RevokedReason == RefreshTokenReasons.Rotated)
                    {

                        // Rotated only moments ago: most likely the same person's second request racing the first
                        // (two tabs, or two calls at once). Not theft, so ask the caller to retry.
                        var rotatedAgo = storedToken.RevokedAt.HasValue
                            ? DateTime.UtcNow - storedToken.RevokedAt.Value
                            : TimeSpan.MaxValue;

                        if (rotatedAgo <= RotationGracePeriod)
                        {
                            _securityLogger.LogTokenRefreshFailed("Refresh token was rotated moments ago (concurrent request)");
                            return RefreshInProgress();
                        }

                        await _securityLogger.LogTokenReuseDetected(storedToken.UserId, refreshToken);
                        await _refreshTokenService.RevokeAllUserTokensAsync(
                            storedToken.UserId, "Token reuse detected - possible theft");
                        _securityLogger.LogAllTokensRevoked(storedToken.UserId, "Token reuse detected during refresh");

                        return UnauthorizedError(
                            "Security alert: This token has been revoked",
                            "TOKEN_REUSE_DETECTED",
                            "This token has already been used. For security, all your sessions have been terminated. Please login again.");
                    }

                    _securityLogger.LogTokenRefreshFailed("Refresh token was revoked");
                    return UnauthorizedError("Session ended", "SESSION_ENDED", "Please login again.");
                }

                // Step 4: expired?
                var now = DateTime.UtcNow;
                if (storedToken.Expires < now)
                {
                    var minutesExpired = (now - storedToken.Expires).TotalMinutes;
                    _securityLogger.LogTokenRefreshFailed($"Refresh token expired {minutesExpired:F0} minutes ago");
                    return UnauthorizedError("Refresh token has expired", "TOKEN_EXPIRED", "Please login again.");
                }

                // Step 5: account must still be usable (not deactivated, not locked, not deleted)
                if (!await _userService.IsAccountUsableAsync(storedToken.UserId))
                {
                    await _refreshTokenService.RevokeAllUserTokensAsync(
                        storedToken.UserId, "Account locked, deactivated or removed");
                    _securityLogger.LogTokenRefreshFailed("Account is locked or deactivated");
                    return UnauthorizedError("Account unavailable", "ACCOUNT_UNAVAILABLE", "Please login again.");
                }

                // Step 6: new access token with CURRENT roles from the database
                var claims = await _userService.GetClaimsByIdAsync(storedToken.UserId);
                var newAccessToken = _tokenService.GenerateAccessToken(claims);

                // Step 7: rotate the refresh token
                var newTokenDto = await _refreshTokenService.RotateRefreshTokenWithTrackingAsync(
                    storedToken.UserId, refreshToken, RefreshTokenDays);

                if (newTokenDto == null)
                {
                    // Another request rotated this token between our check and now: same situation as above
                    _securityLogger.LogTokenRefreshFailed("Token rotation lost to a concurrent request");
                    return RefreshInProgress();
                }

                //if (newTokenDto == null)
                //{
                //    _securityLogger.LogTokenRefreshFailed("Token rotation failed");
                //    return UnauthorizedError("Token rotation failed", "ROTATION_FAILED", "Unable to rotate refresh token");
                //}

                // Step 8: new refresh token cookie
                SetRefreshTokenCookie(newTokenDto.Token, newTokenDto.Expires);
                _securityLogger.LogTokenRotation(storedToken.UserId);

                // Report the real lifetime so clients schedule refreshes correctly
                var accessTokenMinutes = _configuration.GetValue("JwtSettings:AccessTokenExpirationMinutes", 3);

                return Ok(ApiResponse<object>.SuccessResponse(
                    data: new
                    {
                        AccessToken = newAccessToken,
                        ExpiresIn = accessTokenMinutes * 60,
                        TokenType = "Bearer"
                    },
                    message: "Access token refreshed successfully"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error in RefreshAccessToken");
                _securityLogger.LogTokenRefreshFailed("Unexpected error during token refresh");
                return InternalError();
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // Logout
        // ═══════════════════════════════════════════════════════════════

        // AllowAnonymous on purpose: the access token only lives a few minutes, so by the time the
        // user clicks "Logout" it may already be expired. The refresh cookie still identifies the session.
        [HttpPost("logout")]
        [AllowAnonymous]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> Logout()
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

            if (string.IsNullOrEmpty(userId) && Request.Cookies.TryGetValue(RefreshCookieName, out var refreshToken))
            {
                var storedToken = await _refreshTokenRetriver.GetByToken(refreshToken);
                userId = storedToken?.UserId;
            }

            if (!string.IsNullOrEmpty(userId))
            {
                // Deleting the cookie is not enough: the token must stop working on the server too
                await _refreshTokenService.RevokeAllUserTokensAsync(userId, "User logout");
                _securityLogger.LogLogout(userId);
            }

            Response.Cookies.Delete(RefreshCookieName, BuildRefreshCookieOptions());

            return Ok(ApiResponse<object>.SuccessResponse(data: null, message: "Logged out successfully"));
        }

        // ═══════════════════════════════════════════════════════════════
        // Password reset and e-mail confirmation
        // ═══════════════════════════════════════════════════════════════

        [HttpPost("forgot-password")]
        [AllowAnonymous]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordDto dto)
        {
            const string genericMessage = "If the email exists, a password reset link has been sent.";

            try
            {
                //var uiBaseUrl = _configuration["ClientApp:BaseUrl"]?.TrimEnd('/') ?? "https://localhost:7065";
                var uiBaseUrl = _configuration["ClientApp:BaseUrl"]!.TrimEnd('/');
                var resetPasswordUrl = $"{uiBaseUrl}/Account/ResetPassword";

                // UserService handles token generation, email send AND security logging
                await _userService.ForgotPasswordAsync(dto.Email, resetPasswordUrl);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error in forgot password for {Email}", dto.Email);
            }

            // Always the same answer (prevents user enumeration)
            return Ok(ApiResponse<object>.SuccessResponse(data: null, message: genericMessage));
        }

        [HttpPost("reset-password")]
        [AllowAnonymous]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordDto dto)
        {
            try
            {
                var result = await _userService.ResetPasswordAsync(dto.Email, dto.Token, dto.NewPassword);

                if (result.Succeeded)
                {
                    // A password reset must end every existing session, including stolen refresh tokens
                    var user = await _userService.GetUserByEmailAsync(dto.Email);
                    if (user != null)
                    {
                        await _refreshTokenService.RevokeAllUserTokensAsync(user.Id.ToString(), "Password reset");
                    }

                    return Ok(ApiResponse<object>.SuccessResponse(data: null, message: "Password reset successfully"));
                }

                return BadRequest(ApiResponse<object>.FailureResponse(
                    message: "Password reset failed",
                    errors: result.Errors.Select(e => new Error("RESET_FAILED", e.Description)).ToList()));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during password reset for {Email}", dto.Email);
                return InternalError();
            }
        }

        [HttpGet("confirm-email")]
        [AllowAnonymous]
        [EnableRateLimiting("auth")]
        
        public async Task<IActionResult> ConfirmEmail(string userId, string token)
        {
            try
            {
                var result = await _userService.ConfirmEmailAsync(userId, token, _emailSender);

                if (result.Succeeded)
                {
                    return Ok(ApiResponse<object>.SuccessResponse(
                        data: null,
                        message: "Email confirmed successfully. You can now login."));
                }

                return BadRequest(ApiResponse<object>.FailureResponse(
                    message: "Email confirmation failed",
                    errors: result.Errors.Select(e => new Error("CONFIRMATION_FAILED", e.Description)).ToList()));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during email confirmation for user {UserId}", userId);
                return InternalError();
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // Helpers
        // ═══════════════════════════════════════════════════════════════

        private IActionResult UnauthorizedError(string message, string code, string detail) =>
            Unauthorized(ApiResponse<object>.FailureResponse(
                message: message,
                errors: new List<Error> { new Error(code, detail) }));

        private IActionResult InternalError() =>
            StatusCode(500, ApiResponse<object>.FailureResponse(
                message: "An unexpected error occurred",
                errors: new List<Error> { new Error("INTERNAL_ERROR", "Please try again later") }));

        private static readonly TimeSpan RotationGracePeriod = TimeSpan.FromSeconds(10);

        private IActionResult RefreshInProgress() =>
            StatusCode(StatusCodes.Status409Conflict, ApiResponse<object>.FailureResponse(
                message: "Refresh already in progress",
                errors: new List<Error>
                {
            new Error("REFRESH_IN_PROGRESS", "This session was just renewed by another request. Please try again.")
                }));

        private void SetRefreshTokenCookie(string token, DateTime expiresUtc) =>
            Response.Cookies.Append(RefreshCookieName, token, BuildRefreshCookieOptions(expiresUtc));

        // SameSite=None is required because the UI and the API are different sites; it needs Secure
        private static CookieOptions BuildRefreshCookieOptions(DateTime? expiresUtc = null) => new()
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.None,
            Path = "/",
            Expires = expiresUtc
        };
    }
}













