using Business.Constants;
using Business.Contracts;
using Business.Contracts.Logging;
using Business.DTOS;
using Domains;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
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
                var uiBaseUrl = _configuration["ClientApp:BaseUrl"] ?? "https://localhost:7065";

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
                    return Unauthorized(ApiResponse<object>.FailureResponse(
                        message: "Invalid credentials",
                        errors: userResult.Errors.Select(e => new Error("INVALID_CREDENTIALS", e)).ToList()));
                }

                // Claims carry the CURRENT roles from the database
                var (claims, user) = await _userService.GetClaimsAsync(loginDto.Email);

                var accessToken = _tokenService.GenerateAccessToken(claims);
                var refreshToken = _tokenService.GenerateRefreshToken();
                var expires = DateTime.UtcNow.AddDays(RefreshTokenDays);

                // Revokes the user's previous active refresh tokens and stores the new one
                await _refreshTokenService.RefreshToken(new RefreshTokenDto
                {
                    Token = refreshToken,
                    UserId = user.Id.ToString(),
                    Expires = expires,
                    CurrentState = 1
                });

                SetRefreshTokenCookie(refreshToken, expires);

                return Ok(new LoginResponse
                {
                    AccessToken = accessToken,
                    RefreshToken = refreshToken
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
                    _securityLogger.LogTokenRefreshFailed("Token rotation failed");
                    return UnauthorizedError("Token rotation failed", "ROTATION_FAILED", "Unable to rotate refresh token");
                }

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
                var uiBaseUrl = _configuration["ClientApp:BaseUrl"]?.TrimEnd('/') ?? "https://localhost:7065";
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


















//using Azure.Core;
//using Business.Constants;
//using Business.Contracts;
//using Business.Contracts.Logging;
//using Business.DTOS;
//using DataAccessLayer.UserModels;
//using Domains;
//using Microsoft.AspNetCore.Authentication;
//using Microsoft.AspNetCore.Authentication.BearerToken;
//using Microsoft.AspNetCore.Authentication.Cookies;
//using Microsoft.AspNetCore.Authorization;
//using Microsoft.AspNetCore.Identity;
//using Microsoft.AspNetCore.Mvc;
//using Microsoft.AspNetCore.RateLimiting;
//using Microsoft.AspNetCore.WebUtilities;
//using Microsoft.EntityFrameworkCore.Internal;
//using System.Security.Claims;
//using WebApi.Models;
//using WebApi.Services;

//namespace WebApi.Controllers
//{
//    /// <summary>
//    /// API controller handling JWT token-based authentication endpoints.
//    /// Provides registration, login, token refresh, password reset, and email confirmation functionality.
//    /// 
//    /// ARCHITECTURE OVERVIEW:
//    /// This controller is part of the WebApi project and handles stateless JWT authentication.
//    /// It works in conjunction with the UI project's cookie-based authentication:
//    /// 
//    /// AUTHENTICATION FLOW:
//    /// 1. User submits login via UI (AccountController)
//    /// 2. UI calls THIS controller's /api/auth/login endpoint
//    /// 3. THIS controller validates credentials via UserService
//    /// 4. THIS controller generates JWT access token + refresh token
//    /// 5. Tokens are returned to UI, which stores them:
//    ///    - Access token: Stored in UI authentication claims
//    ///    - Refresh token: Stored in HttpOnly cookie
//    /// 6. Subsequent API calls from UI include JWT access token in Authorization header
//    /// 7. When access token expires, UI calls /api/auth/refresh-access-token with refresh token
//    /// 
//    /// KEY ENDPOINTS:
//    /// - POST /api/auth/register: Create new user account
//    /// - POST /api/auth/login: Validate credentials and issue JWT tokens
//    /// - POST /api/auth/refresh-access-token: Issue new access token using refresh token
//    /// - POST /api/auth/forgot-password: Generate and email password reset token
//    /// - POST /api/auth/reset-password: Reset password using emailed token
//    /// - GET /api/auth/confirm-email: Confirm user email address
//    /// 
//    /// SECURITY FEATURES:
//    /// - Rate limiting on auth endpoints (login, register, password reset)
//    /// - Account lockout after failed login attempts
//    /// - Refresh token rotation (single-use tokens)
//    /// - Security event logging for auditing
//    /// - HTTPS-only cookies for refresh tokens
//    /// </summary>
//    [Route("api/[controller]")]
//    [ApiController]
//    public class AuthController : ControllerBase
//    {
//        private readonly IRefreshToken _refreshTokenService;
//        private readonly IWebApiUserService _userService;
//        private readonly TokenService _tokenService;
//        private readonly IRefreshTokenRetriver _refreshTokenRetriver;
//        private readonly ILogger<AuthController> _logger;
//        private readonly ISecurityEventLogger _securityLogger;
//        private readonly IEmailSender _emailSender;
//        private readonly IConfiguration _configuration;


//        public AuthController(
//            IRefreshToken refreshTokenService,
//            IWebApiUserService userService,
//            TokenService tokenService,
//            UserManager<ApplicationUser> userManager,
//            ILogger<AuthController> logger,
//            IRefreshTokenRetriver refreshTokenRetriver,
//            ISecurityEventLogger securityLogger,
//            IEmailSender emailSender,
//            IConfiguration configuration)
//        {
//            _refreshTokenService = refreshTokenService;
//            _userService = userService;
//            _tokenService = tokenService;
//            _refreshTokenRetriver = refreshTokenRetriver;
//            _logger = logger;
//            _securityLogger = securityLogger;
//            _emailSender = emailSender;
//            _configuration = configuration;
//        }

//        /// <summary>
//        /// [DIAGNOSTIC ENDPOINT] Verifies JWT authentication is working.
//        /// Returns 401 if not authenticated, 400 if authenticated (with message explaining UI shouldn't call this).
//        /// 
//        /// NOTE: This endpoint is primarily for testing/debugging JWT authentication.
//        /// The UI should NOT call this endpoint - it already has the access token from the login flow.
//        /// </summary>
//        /// <returns>401 Unauthorized if not authenticated, 400 BadRequest if authenticated</returns>
//        [HttpGet("get-token")]
//        [Authorize]  // ✅ Requires valid JWT in Authorization header
//        public IActionResult GetToken()
//        {
//            // Check if user is authenticated via JWT
//            if (!User.Identity?.IsAuthenticated ?? true)
//            {
//                return Unauthorized(new { message = "Not authenticated" });
//            }

//            // If user reached here, they have a valid JWT token
//            // But UI shouldn't call this endpoint - it already has the token!
//            return BadRequest(new { message = "This endpoint is for authenticated API requests only" });
//        }


//        [HttpPost("register")]
//        [EnableRateLimiting("auth")]  // ✅ Rate limit to prevent registration spam

//        public async Task<IActionResult> Register([FromBody] UserDto userDto)
//        {
//            try
//            {
//                // ✅ Get UI base URL from configuration
//                var uiBaseUrl = _configuration["ClientApp:BaseUrl"] ?? "https://localhost:7065";

//                // ✅ UserService handles: validation, user creation, role assignment, 
//                // email token generation, email send, logging
//                var result = await _userService.RegisterAsync(userDto, _emailSender, uiBaseUrl);

//                if (!result.Success)
//                {
//                    return BadRequest(ApiResponse<object>.FailureResponse(
//                        message: "Registration failed",
//                        errors: result.Errors.Select(e => new Error("VALIDATION_ERROR", e)).ToList()
//                    ));
//                }

//                return Ok(ApiResponse<object>.SuccessResponse(
//                    data: null,
//                    message: result.Errors?.FirstOrDefault() ?? "User registered successfully."
//                ));
//            }
//            catch (Exception ex)
//            {
//                _logger.LogCritical(ex, "💥 CRITICAL ERROR in Register for {Email}", userDto.Email);

//                return StatusCode(500, ApiResponse<object>.FailureResponse(
//                    message: "An unexpected error occurred",
//                    errors: new List<Error> { new Error("INTERNAL_ERROR", "Please contact support") }
//                ));
//            }
//        }


//        [HttpPost("login")]
//        [EnableRateLimiting("auth")]  // ✅ Rate limit to prevent brute-force attacks
//        public async Task<IActionResult> LoginAsync([FromBody] LoginDto loginDto)
//        {
//            try
//            {
//                var userResult = await _userService.LoginAsync(loginDto);


//                if (!userResult.Success)
//                {
//                    return Unauthorized(ApiResponse<object>.FailureResponse(
//                        message: "Invalid credentials",
//                        errors: userResult.Errors.Select(e => new Error("INVALID_CREDENTIALS", e)).ToList()
//                    ));
//                }

//                //var userData = await GetClaims(loginDto.Email);
//                var userData = await _userService.GetClaimsAsync(loginDto.Email);
//                var claims = userData.Item1;
//                UserDto user = userData.Item2;

//                var accessToken = _tokenService.GenerateAccessToken(claims);
//                var refreshToken = _tokenService.GenerateRefreshToken();

//                var storedToken = new RefreshTokenDto
//                {
//                    Token = refreshToken,
//                    UserId = user.Id.ToString(),
//                    Expires = DateTime.UtcNow.AddDays(7),
//                    CurrentState = 1
//                };

//                await _refreshTokenService.RefreshToken(storedToken);

//                Response.Cookies.Append("RefreshToken", refreshToken, new CookieOptions
//                {
//                    HttpOnly = true,
//                    Secure = true,
//                    SameSite = SameSiteMode.None,  // ✅ Must be None for cross-site
//                    Path = "/",
//                    Expires = storedToken.Expires,

//                });



//                return Ok(new LoginResponse
//                {
//                    AccessToken = accessToken,
//                    RefreshToken = refreshToken
//                });
//            }
//            catch (Exception ex)
//            {
//                _logger.LogError(ex, "💥 EXCEPTION in API Login for {Email}", loginDto.Email);
//                return StatusCode(500, new { message = "Internal server error", error = ex.Message });
//            }
//        }

//        [HttpPost("refresh-access-token")]
//        [EnableRateLimiting("token-refresh")]
//        public async Task<IActionResult> RefreshAccessToken()
//        {
//            try
//            {
//                // Step 1: cookie present?
//                if (!Request.Cookies.TryGetValue("RefreshToken", out var refreshToken))
//                {
//                    _securityLogger.LogTokenRefreshFailed("No refresh token in cookie");
//                    return Unauthorized(ApiResponse<object>.FailureResponse(
//                        message: "No refresh token found",
//                        errors: new List<Error> { new Error("NO_REFRESH_TOKEN", "Refresh token cookie is missing") }));
//                }

//                // Step 2: known token? (GetByToken now returns null instead of throwing)
//                var storedToken = await _refreshTokenRetriver.GetByToken(refreshToken);
//                if (storedToken == null)
//                {
//                    _securityLogger.LogTokenRefreshFailed("Invalid or unknown refresh token");
//                    return Unauthorized(ApiResponse<object>.FailureResponse(
//                        message: "Invalid refresh token",
//                        errors: new List<Error> { new Error("INVALID_REFRESH_TOKEN", "Token not found") }));
//                }

//                // Step 3: revoked?
//                if (storedToken.CurrentState == 2)
//                {
//                    // Only a token that was already ROTATED and is now replayed signals possible theft.
//                    // Tokens revoked for other reasons (new login elsewhere, account locked, security alert)
//                    // simply mean the session is over.
//                    if (storedToken.RevokedReason == RefreshTokenReasons.Rotated)
//                    {
//                        await _securityLogger.LogTokenReuseDetected(storedToken.UserId, refreshToken);
//                        await _refreshTokenService.RevokeAllUserTokensAsync(
//                            storedToken.UserId, "Token reuse detected - possible theft");
//                        _securityLogger.LogAllTokensRevoked(storedToken.UserId, "Token reuse detected during refresh");

//                        return Unauthorized(ApiResponse<object>.FailureResponse(
//                            message: "Security alert: This token has been revoked",
//                            errors: new List<Error>
//                            {
//                        new Error("TOKEN_REUSE_DETECTED",
//                            "This token has already been used. For security, all your sessions have been terminated. Please login again.")
//                            }));
//                    }

//                    _securityLogger.LogTokenRefreshFailed("Refresh token was revoked");
//                    return Unauthorized(ApiResponse<object>.FailureResponse(
//                        message: "Session ended",
//                        errors: new List<Error> { new Error("SESSION_ENDED", "Please login again.") }));
//                }

//                // Step 4: expired?
//                var now = DateTime.UtcNow;
//                if (storedToken.Expires < now)
//                {
//                    var minutesExpired = (now - storedToken.Expires).TotalMinutes;
//                    _securityLogger.LogTokenRefreshFailed($"Refresh token expired {minutesExpired:F0} minutes ago");
//                    return Unauthorized(ApiResponse<object>.FailureResponse(
//                        message: "Refresh token has expired",
//                        errors: new List<Error> { new Error("TOKEN_EXPIRED", "Please login again.") }));
//                }

//                // Step 5 (NEW): account must still be usable (not deactivated, not locked, not deleted)
//                if (!await _userService.IsAccountUsableAsync(storedToken.UserId))
//                {
//                    await _refreshTokenService.RevokeAllUserTokensAsync(
//                        storedToken.UserId, "Account locked, deactivated or removed");
//                    _securityLogger.LogTokenRefreshFailed("Account is locked or deactivated");

//                    return Unauthorized(ApiResponse<object>.FailureResponse(
//                        message: "Account unavailable",
//                        errors: new List<Error> { new Error("ACCOUNT_UNAVAILABLE", "Please login again.") }));
//                }

//                // Step 6: new access token with CURRENT roles from the database
//                var claims = await _userService.GetClaimsByIdAsync(storedToken.UserId);
//                var newAccessToken = _tokenService.GenerateAccessToken(claims);

//                // Step 7: rotate the refresh token
//                var newTokenDto = await _refreshTokenService.RotateRefreshTokenWithTrackingAsync(
//                    storedToken.UserId, refreshToken, daysValid: 7);

//                if (newTokenDto == null)
//                {
//                    _securityLogger.LogTokenRefreshFailed("Token rotation failed");
//                    return Unauthorized(ApiResponse<object>.FailureResponse(
//                        message: "Token rotation failed",
//                        errors: new List<Error> { new Error("ROTATION_FAILED", "Unable to rotate refresh token") }));
//                }

//                // Step 8: new refresh token cookie
//                Response.Cookies.Append("RefreshToken", newTokenDto.Token, new CookieOptions
//                {
//                    HttpOnly = true,
//                    Secure = true,
//                    SameSite = SameSiteMode.None,
//                    Path = "/",
//                    Expires = newTokenDto.Expires
//                });

//                _securityLogger.LogTokenRotation(storedToken.UserId);

//                // Report the real lifetime so clients schedule refreshes correctly
//                var accessTokenMinutes = _configuration.GetValue("JwtSettings:AccessTokenExpirationMinutes", 3);

//                return Ok(ApiResponse<object>.SuccessResponse(
//                    data: new
//                    {
//                        AccessToken = newAccessToken,
//                        ExpiresIn = accessTokenMinutes * 60,
//                        TokenType = "Bearer"
//                    },
//                    message: "Access token refreshed successfully"));
//            }
//            catch (Exception ex)
//            {
//                _logger.LogCritical(ex, "🚨 CRITICAL ERROR in RefreshAccessToken");
//                _securityLogger.LogTokenRefreshFailed("Unexpected error during token refresh");

//                return StatusCode(500, ApiResponse<object>.FailureResponse(
//                    message: "An unexpected error occurred",
//                    errors: new List<Error> { new Error("INTERNAL_ERROR", "Please try again later") }));
//            }
//        }

//        [HttpPost("logout")]
//        [Authorize]  // ✅ Must be authenticated to logout
//        public IActionResult Logout()
//        {
//            // Get user ID from JWT claims for logging
//            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

//            if (!string.IsNullOrEmpty(userId))
//            {
//                // Log logout event for security auditing
//                _securityLogger.LogLogout(userId);
//            }

//            // Delete refresh token cookie (prevent reuse)
//            Response.Cookies.Delete("RefreshToken");

//            return Ok(ApiResponse<object>.SuccessResponse(
//                data: null,
//                message: "Logged out successfully"
//            ));
//        }


//        [HttpPost("forgot-password")]
//        [AllowAnonymous]
//        [EnableRateLimiting("auth")]
//        public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordDto dto)
//        {
//            try
//            {
//                // ✅ Get UI base URL from configuration
//                var uiBaseUrl = _configuration["ClientApp:BaseUrl"]?.TrimEnd('/') ?? "https://localhost:7065";
//                var resetPasswordUrl = $"{uiBaseUrl}/Account/ResetPassword";

//                // ✅ UserService handles token generation, email send, AND security logging
//                await _userService.ForgotPasswordAsync(dto.Email, resetPasswordUrl);

//                // ✅ Always return generic success (prevents username enumeration)
//                return Ok(ApiResponse<object>.SuccessResponse(
//                    data: null,
//                    message: "If the email exists, a password reset link has been sent."
//                ));
//            }
//            catch (Exception ex)
//            {
//                _logger.LogError(ex, "💥 Unexpected error in forgot password for {Email}", dto.Email);

//                // ✅ Still return generic success (security best practice)
//                return Ok(ApiResponse<object>.SuccessResponse(
//                    data: null,
//                    message: "If the email exists, a password reset link has been sent."
//                ));
//            }
//        }

//        [HttpPost("reset-password")]
//        [AllowAnonymous]
//        [EnableRateLimiting("auth")]
//        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordDto dto)
//        {
//            try
//            {
//                // ✅ UserService handles all validation AND security logging
//                var result = await _userService.ResetPasswordAsync(dto.Email, dto.Token, dto.NewPassword);

//                if (result.Succeeded)
//                {
//                    return Ok(ApiResponse<object>.SuccessResponse(
//                        data: null,
//                        message: "Password reset successfully"
//                    ));
//                }

//                // Return validation errors without duplicating security logging
//                var errorList = result.Errors.Select(e => new Error("RESET_FAILED", e.Description)).ToList();
//                return BadRequest(ApiResponse<object>.FailureResponse(
//                    message: "Password reset failed",
//                    errors: errorList
//                ));
//            }
//            catch (Exception ex)
//            {
//                _logger.LogError(ex, "💥 Exception during password reset for {Email}", dto.Email);
//                return StatusCode(500, ApiResponse<object>.FailureResponse(
//                    message: "An unexpected error occurred",
//                    errors: new List<Error> { new Error("INTERNAL_ERROR", "Please try again later") }
//                ));
//            }
//        }


//        [HttpGet("confirm-email")]
//        [AllowAnonymous]  // ✅ Must allow unauthenticated access (user is confirming email)
//        public async Task<IActionResult> ConfirmEmail(string userId, string token)
//        {
//            try
//            {
//                // ✅ UserService handles validation, confirmation, email send, AND security logging
//                var result = await _userService.ConfirmEmailAsync(userId, token, _emailSender);

//                if (result.Succeeded)
//                {
//                    return Ok(ApiResponse<object>.SuccessResponse(
//                        data: null,
//                        message: "Email confirmed successfully. You can now login."
//                    ));
//                }

//                // ✅ Return validation errors without duplicating security logging
//                var errorList = result.Errors.Select(e => new Error("CONFIRMATION_FAILED", e.Description)).ToList();
//                return BadRequest(ApiResponse<object>.FailureResponse(
//                    message: "Email confirmation failed",
//                    errors: errorList
//                ));
//            }
//            catch (Exception ex)
//            {
//                _logger.LogError(ex, "💥 Exception during email confirmation for user {UserId}", userId);
//                return StatusCode(500, ApiResponse<object>.FailureResponse(
//                    message: "An unexpected error occurred",
//                    errors: new List<Error> { new Error("INTERNAL_ERROR", "Please try again later") }
//                ));
//            }
//        }

//    }
//}
