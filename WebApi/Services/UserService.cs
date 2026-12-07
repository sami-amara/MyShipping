

using Business.Constants;
using Business.Contracts;
using Business.Contracts.Logging;
using Business.DTOS;
using Business.Services;
using Business.Services.Logging;
using DataAccessLayer.UserModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Security.Claims;

namespace WebApi.Services
{
    /// <summary>
    /// WebApi-side user service for JWT token-based authentication.
    /// It validates credentials for AuthController, builds the claims that go into the
    /// JWT, and handles registration, e-mail confirmation and password reset.
    /// It is SEPARATE from the UI project's UserService, which signs users in with cookies.
    ///
    /// FLOW:
    /// 1. UI calls WebApi /api/auth/login with email/password
    /// 2. AuthController calls LoginAsync() here to validate the credentials
    /// 3. AuthController builds the JWT from GetClaimsAsync() and issues a refresh token
    /// 4. UI stores the access token in its cookie claims and the refresh token in an HttpOnly cookie
    /// </summary>
    public class UserService : IWebApiUserService
    {
        private const string DefaultRole = "User";
        private const string InvalidCredentialsMessage = "Invalid email or password";
        private const string LockedAccountMessage = "Your account is locked. Please try again later or contact your administrator.";

        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IRefreshTokenRetriver _refreshTokenRetriver;
        private readonly ILogger<UserService> _logger;
        private readonly ISecurityEventLogger _securityEventLogger;
        private readonly IEmailSender _emailSender;
        private readonly AccountAuditService _auditService;
        public UserService(
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            IRefreshTokenRetriver refreshTokenRetriver,
            IHttpContextAccessor httpContextAccessor,
            ILogger<UserService> logger,
            ISecurityEventLogger securityEventLogger,
            IEmailSender emailSender, 
            AccountAuditService accountAuditService)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _refreshTokenRetriver = refreshTokenRetriver;
            _httpContextAccessor = httpContextAccessor;
            _logger = logger;
            _securityEventLogger = securityEventLogger;
            _emailSender = emailSender;
            _auditService = accountAuditService;
        }

        // ═══════════════════════════════════════════════════════════════
        // Login
        // ═══════════════════════════════════════════════════════════════

        public async Task<UserResultDto> LoginAsync(LoginDto loginDto)
        {
            var user = await _userManager.FindByEmailAsync(loginDto.Email);
            if (user == null)
            {
                await _securityEventLogger.LogFailedLogin(loginDto.Email, "User not found");
                return Fail(InvalidCredentialsMessage);
            }

            var isPasswordValid = await _userManager.CheckPasswordAsync(user, loginDto.Password);

            // A locked or deactivated state is only revealed to someone who knows the password.
            // Otherwise the response would tell an attacker which accounts exist.
            if (await _userManager.IsLockedOutAsync(user))
            {
                if (!isPasswordValid)
                {
                    await _securityEventLogger.LogFailedLogin(loginDto.Email, "Invalid password (account locked)");
                    return Fail(InvalidCredentialsMessage);
                }

                var lockoutEnd = await _userManager.GetLockoutEndDateAsync(user);
                await _securityEventLogger.LogAccountLockout(user.Id, user.Email, lockoutEnd);

                return new UserResultDto
                {
                    Success = false,
                    IsLockedOut = true,
                    LockoutEnd = lockoutEnd,
                    Errors = new[] { LockedAccountMessage }
                };
            }

            if (!isPasswordValid)
            {
                // Identity locks the account automatically after the configured number of failures
                await _userManager.AccessFailedAsync(user);
                await _securityEventLogger.LogFailedLogin(loginDto.Email, "Invalid password");

                if (await _userManager.IsLockedOutAsync(user))
                {
                    var lockoutEnd = await _userManager.GetLockoutEndDateAsync(user);
                    await _securityEventLogger.LogAccountLockout(user.Id, user.Email, lockoutEnd);
                }

                // Same generic answer whether or not this attempt triggered the lockout
                return Fail(InvalidCredentialsMessage);
            }

            if (user.IsDeactivated)
            {
                await _securityEventLogger.LogFailedLogin(loginDto.Email, "Account deactivated");
                return Fail(InvalidCredentialsMessage);
            }

            await _userManager.ResetAccessFailedCountAsync(user);
            _securityEventLogger.LogSuccessfulLogin(user.Id, user.Email);

            return new UserResultDto { Success = true };
        }

        public async Task<bool> IsAccountUsableAsync(string userId)
        {
            var user = await _userManager.FindByIdAsync(userId);
            return user != null && !user.IsDeactivated && !await _userManager.IsLockedOutAsync(user);
        }

        // ═══════════════════════════════════════════════════════════════
        // Claims (always built from the CURRENT roles in the database)
        // ═══════════════════════════════════════════════════════════════

        public async Task<(Claim[] Claims, UserDto User)> GetClaimsAsync(string email)
        {
            var user = await _userManager.FindByEmailAsync(email)
                ?? throw new InvalidOperationException("User not found.");

            var roles = await _userManager.GetRolesAsync(user);

            return (BuildClaims(user, roles), ToUserDto(user, roles.FirstOrDefault() ?? DefaultRole));
        }

        public async Task<Claim[]> GetClaimsByIdAsync(string userId)
        {
            var user = await _userManager.FindByIdAsync(userId)
                ?? throw new InvalidOperationException("User not found.");

            var roles = await _userManager.GetRolesAsync(user);

            return BuildClaims(user, roles);
        }

        private static Claim[] BuildClaims(ApplicationUser user, IList<string> roles)
        {
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id),
                new Claim(ClaimTypes.Name, user.Email!),
                new Claim(ClaimTypes.Email, user.Email!)
            };

            if (roles.Count == 0)
            {
                claims.Add(new Claim(ClaimTypes.Role, DefaultRole));
            }
            else
            {
                claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));
            }

            return claims.ToArray();
        }

        // ═══════════════════════════════════════════════════════════════
        // Current user
        // ═══════════════════════════════════════════════════════════════

        public Guid GetLoggedInUser()
        {
            if (TryGetUserIdFromJwt(out var jwtUserId))
            {
                return jwtUserId;
            }

            var refreshToken = GetRefreshTokenFromRequest();
            if (!string.IsNullOrEmpty(refreshToken))
            {
                var data = _refreshTokenRetriver.GetByToken(refreshToken).GetAwaiter().GetResult();
                if (TryGetUserIdFromActiveToken(data, out var tokenUserId))
                {
                    return tokenUserId;
                }
            }

            throw new InvalidOperationException("User ID not found in claims. User might not be authenticated.");
        }

        public async Task<Guid> GetLoggedInUserAsync()
        {
            if (TryGetUserIdFromJwt(out var jwtUserId))
            {
                return jwtUserId;
            }

            var refreshToken = GetRefreshTokenFromRequest();
            if (!string.IsNullOrEmpty(refreshToken))
            {
                var data = await _refreshTokenRetriver.GetByToken(refreshToken);
                if (TryGetUserIdFromActiveToken(data, out var tokenUserId))
                {
                    return tokenUserId;
                }
            }

            throw new InvalidOperationException("User ID not found in claims. User might not be authenticated.");
        }

        private bool TryGetUserIdFromJwt(out Guid userId)
        {
            var claim = _httpContextAccessor.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(claim, out userId);
        }

        private string? GetRefreshTokenFromRequest()
        {
            var request = _httpContextAccessor.HttpContext?.Request;
            return request?.Cookies["RefreshToken"]
                   ?? request?.Headers["X-Refresh-Token"].FirstOrDefault();
        }

        // Only an ACTIVE, unexpired refresh token may identify a user
        private static bool TryGetUserIdFromActiveToken(RefreshTokenDto? token, out Guid userId)
        {
            userId = Guid.Empty;
            return token is { CurrentState: 1 }
                   && token.Expires > DateTime.UtcNow
                   && Guid.TryParse(token.UserId, out userId);
        }

        // ═══════════════════════════════════════════════════════════════
        // User lookup
        // ═══════════════════════════════════════════════════════════════

        public async Task<UserDto> GetUserByIdAsync(string userid)
        {
            var user = await _userManager.FindByIdAsync(userid);
            if (user == null) return null;

            return ToUserDto(user, await GetPrimaryRoleAsync(user));
        }

        public async Task<UserDto> GetUserByEmailAsync(string email)
        {
            var user = await _userManager.FindByEmailAsync(email);
            if (user == null) return null;

            return ToUserDto(user, await GetPrimaryRoleAsync(user));
        }

        public async Task<string?> GetUserDisplayNameAsync(Guid? userId)
        {
            if (!userId.HasValue) return null;

            var user = await _userManager.FindByIdAsync(userId.Value.ToString());
            if (user == null) return null;

            var fullName = $"{user.FirstName} {user.LastName}".Trim();
            return !string.IsNullOrWhiteSpace(fullName) ? fullName : user.UserName;
        }

        //public async Task<Dictionary<Guid, string>> GetUserDisplayNamesAsync(IEnumerable<Guid?> userIds)
        //{
        //    var validIds = userIds.Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToList();
        //    if (!validIds.Any()) return new Dictionary<Guid, string>();

        //    var strIds = validIds.Select(id => id.ToString()).ToList();

        //    return await _userManager.Users
        //        .AsNoTracking()
        //        .Where(u => strIds.Contains(u.Id))
        //        .Select(u => new
        //        {
        //            u.Id,
        //            DisplayName = !string.IsNullOrWhiteSpace(u.FirstName + " " + u.LastName)
        //                ? (u.FirstName + " " + u.LastName).Trim()
        //                : u.UserName
        //        })
        //        .ToDictionaryAsync(u => Guid.Parse(u.Id), u => u.DisplayName);
        //}

        private async Task<string> GetPrimaryRoleAsync(ApplicationUser user)
        {
            var roles = await _userManager.GetRolesAsync(user);
            return roles.FirstOrDefault() ?? DefaultRole;
        }

        private static UserDto ToUserDto(ApplicationUser user, string role) => new()
        {
            Id = Guid.Parse(user.Id),
            Email = user.Email ?? string.Empty,
            FirstName = user.FirstName ?? string.Empty,
            LastName = user.LastName ?? string.Empty,
            Phone = user.Phone ?? string.Empty,
            Role = role,
            NotifyByEmail = user.NotifyByEmail,
            NotifyBySms = user.NotifyBySms,
            NotifyShipmentStatusUpdates = user.NotifyShipmentStatusUpdates,
            NotifyMarketing = user.NotifyMarketing,
            DefaultCountryId = user.DefaultCountryId,
            DefaultCityId = user.DefaultCityId,
            DefaultCarrierId = user.DefaultCarrierId,
            DefaultShippingPackageId = user.DefaultShippingPackageId,
            DefaultShippingTypeId = user.DefaultShippingTypeId
        };

        // ═══════════════════════════════════════════════════════════════
        // Registration, e-mail confirmation, password reset
        // ═══════════════════════════════════════════════════════════════

        public async Task<UserResultDto> RegisterAsync(UserDto userDto, IEmailSender emailSender, string uiBaseUrl = "https://localhost:7065")
        {
            var errors = await ValidateRegistrationAsync(userDto);
            if (errors.Count > 0)
            {
                _securityEventLogger.LogRegistrationFailed(userDto.Email, string.Join("; ", errors));
                return new UserResultDto { Success = false, Errors = errors };
            }

            try
            {
                _logger.LogInformation("Attempting to register user: {Email}", userDto.Email);

                var user = new ApplicationUser
                {
                    UserName = userDto.Email,
                    Email = userDto.Email,
                    FirstName = userDto.FirstName,
                    LastName = userDto.LastName,
                    Phone = userDto.Phone,
                    EmailConfirmed = false
                };

                var createResult = await _userManager.CreateAsync(user, userDto.Password);
                if (!createResult.Succeeded)
                {
                    return RegistrationFailed(userDto.Email, createResult);
                }

                var roleResult = await _userManager.AddToRoleAsync(user, DefaultRole);
                if (!roleResult.Succeeded)
                {
                    // Never leave a half-created account behind: a user without a role is unusable
                    await _userManager.DeleteAsync(user);
                    return RegistrationFailed(userDto.Email, roleResult);
                }

                //_securityEventLogger.LogRegistrationSuccess(user.Id, user.Email);
                await TryAuditAsync(user.Id, AuditActions.Registered, user.Email!, "Self-registration through the API");
                var emailSent = await TrySendConfirmationEmailAsync(user, emailSender, uiBaseUrl);

                return new UserResultDto
                {
                    Success = true,
                    Errors = new List<string>
                    {
                        emailSent
                            ? "Registration successful. Please check your email to confirm your account."
                            : "Registration successful but confirmation email failed to send. Please contact support."
                    }
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception during registration for {Email}", userDto.Email);
                _securityEventLogger.LogRegistrationFailed(userDto.Email, $"Exception: {ex.Message}");

                return new UserResultDto
                {
                    Success = false,
                    Errors = new List<string> { "An error occurred during registration. Please try again." }
                };
            }
        }

        private async Task<List<string>> ValidateRegistrationAsync(UserDto userDto)
        {
            var errors = new List<string>();

            if (string.IsNullOrEmpty(userDto.Password))
                errors.Add("Password is required");

            if (string.IsNullOrEmpty(userDto.ConfirmPassword))
                errors.Add("Confirm password is required");

            if (userDto.Password != userDto.ConfirmPassword)
                errors.Add("Password and confirmation password do not match");

            var existingEmail = await _userManager.FindByEmailAsync(userDto.Email);
            if (existingEmail != null)
                errors.Add("Email is already in use");

            var existingUserName = await _userManager.FindByNameAsync(userDto.Email);
            if (existingUserName != null && existingUserName.Id != existingEmail?.Id)
                errors.Add("Username is already in use");

            if (!string.IsNullOrEmpty(userDto.Phone) &&
                await _userManager.Users.AnyAsync(u => u.Phone == userDto.Phone))
            {
                errors.Add("Phone number is already in use");
            }

            return errors;
        }

        private UserResultDto RegistrationFailed(string email, IdentityResult result)
        {
            var messages = result.Errors.Select(e => e.Description).ToList();

            _logger.LogWarning("Registration failed for {Email}: {Errors}", email, string.Join(", ", messages));
            _securityEventLogger.LogRegistrationFailed(email, string.Join("; ", messages));

            return new UserResultDto { Success = false, Errors = messages };
        }

        private async Task<bool> TrySendConfirmationEmailAsync(ApplicationUser user, IEmailSender emailSender, string uiBaseUrl)
        {
            try
            {
                var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);

                var confirmationLink = QueryHelpers.AddQueryString(
                    $"{uiBaseUrl.TrimEnd('/')}/Account/ConfirmEmail",
                    new Dictionary<string, string?>
                    {
                        ["userId"] = user.Id,
                        ["token"] = token
                    });

                var name = WebUtility.HtmlEncode(user.UserName ?? user.Email);
                var body = $@"
                    <p>Hi {name},</p>
                    <p>Please confirm your email address by clicking the link below:</p>
                    <p><a href='{confirmationLink}'>Confirm Email</a></p>
                    <p>If you did not create this account, please ignore this email.</p>";

                await emailSender.SendEmailAsync(user.Email!, "Confirm your email - MyShipping", body);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send confirmation email to {Email}", user.Email);
                return false;
            }
        }

        public async Task<IdentityResult> ConfirmEmailAsync(string userId, string token, IEmailSender emailSender)
        {
            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(token))
            {
                _securityEventLogger.LogEmailConfirmationFailed(userId ?? "unknown", "Missing userId or token");
                return IdentityResult.Failed(new IdentityError { Description = "Invalid confirmation request" });
            }

            var user = await _userManager.FindByIdAsync(userId);
            if (user == null)
            {
                _securityEventLogger.LogEmailConfirmationFailed(userId, "User not found");
                return IdentityResult.Failed(new IdentityError { Description = "User not found" });
            }

            var result = await _userManager.ConfirmEmailAsync(user, token);

            if (!result.Succeeded)
            {
                var errorMessages = string.Join("; ", result.Errors.Select(e => e.Description));
                _securityEventLogger.LogEmailConfirmationFailed(user.Id, errorMessages);
                return result;
            }

            // Welcome email is best-effort and must not turn a successful confirmation into a failure
            try
            {
                var name = WebUtility.HtmlEncode(user.UserName ?? user.Email);
                var body = $"<p>Hi {name},</p><p>Your email has been confirmed successfully. You can now log in.</p>";
                await emailSender.SendEmailAsync(user.Email!, "Welcome to MyShipping", body);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send welcome email to {Email}", user.Email);
            }

            _securityEventLogger.LogEmailConfirmed(user.Id, user.Email);
            return result;
        }

        public async Task ForgotPasswordAsync(string email, string uiResetPasswordUrl)
        {
            // The caller always answers with the same generic message (prevents user enumeration)
            var user = await _userManager.FindByEmailAsync(email);
            if (user == null)
            {
                _securityEventLogger.LogPasswordResetFailed(email, "User not found");
                return;
            }

            try
            {
                var token = await _userManager.GeneratePasswordResetTokenAsync(user);

                var resetLink = QueryHelpers.AddQueryString(
                    uiResetPasswordUrl,
                    new Dictionary<string, string?>
                    {
                        ["email"] = email,
                        ["token"] = token
                    });

                var body = $@"
                    <p>We received a request to reset your password.</p>
                    <p><a href='{resetLink}'>Click here to reset your password</a></p>
                    <p>If you did not request this, please ignore this email.</p>";

                await _emailSender.SendEmailAsync(email, "Reset your password", body);

                _securityEventLogger.LogPasswordResetRequested(email);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to process password reset for {Email}", email);
                _securityEventLogger.LogPasswordResetFailed(email, $"Exception: {ex.Message}");
            }
        }

     
        public async Task<IdentityResult> ResetPasswordAsync(string email, string token, string newPassword)
        {
            var user = await _userManager.FindByEmailAsync(email);
            if (user == null)
            {
                _securityEventLogger.LogPasswordResetFailed(email, "User not found");

                // Generic failure: do not reveal whether the email exists
                return IdentityResult.Failed(new IdentityError { Description = "Unable to reset password." });
            }

            // Identity also rotates the security stamp here
            var result = await _userManager.ResetPasswordAsync(user, token, newPassword);

            if (result.Succeeded)
            {
                _securityEventLogger.LogPasswordResetSuccess(user.Id, user.Email);

                // The person resetting is the account owner, so they are also the one who "initiated" it
                await TryAuditAsync(user.Id, AuditActions.PasswordReset, user.Email!, "Password reset via emailed link");
            }
            else
            {
                var errorMessages = string.Join("; ", result.Errors.Select(e => e.Description));
                _securityEventLogger.LogPasswordResetFailed(email, errorMessages);
            }

            return result;
        }
        // ═══════════════════════════════════════════════════════════════
        // Helpers
        // ═══════════════════════════════════════════════════════════════

        private static UserResultDto Fail(string error) =>
            new() { Success = false, Errors = new[] { error } };

        // ═══════════════════════════════════════════════════════════════
        // CANDIDATES FOR REMOVAL
        // Nothing in AuthController calls these. Before deleting a method, run
        // "Find All References" (Shift+F12). If only the interface and this class show up,
        // delete it here AND from the interface. Admin features belong to the UI project.
        // ═══════════════════════════════════════════════════════════════

        #region Candidates for removal

        // SignOutAsync needs a cookie scheme; this project only has JWT bearer, so it would throw
        public async Task LogoutAsync()
        {
            await _signInManager.SignOutAsync();
        }

        // Loads every user with 2 extra queries each (N+1) and has no paging
        public async Task<IEnumerable<UserDto>> GetAllUsersAsync()
        {
            var users = await _userManager.Users.AsNoTracking().ToListAsync();
            var userDtos = new List<UserDto>();

            foreach (var user in users)
            {
                var dto = ToUserDto(user, await GetPrimaryRoleAsync(user));
                dto.IsLockedOut = await _userManager.IsLockedOutAsync(user);
                userDtos.Add(dto);
            }

            return userDtos;
        }

        // Returns the Identity entity out of the service layer
        public async Task<ApplicationUser> FindByEmailAsync(string email)
        {
            return await _userManager.FindByEmailAsync(email);
        }

        public async Task<string> GeneratePasswordResetTokenAsync(ApplicationUser user)
        {
            return await _userManager.GeneratePasswordResetTokenAsync(user);
        }

        // No change-password endpoint exists in AuthController
        public async Task<IdentityResult> ChangePasswordAsync(string email, string currentPassword, string newPassword)
        {
            var user = await _userManager.FindByEmailAsync(email);
            if (user == null)
            {
                _securityEventLogger.LogPasswordChangeFailed(email, "User not found");
                return IdentityResult.Failed(new IdentityError { Description = "Unable to change password." });
            }

            var result = await _userManager.ChangePasswordAsync(user, currentPassword, newPassword);

            if (result.Succeeded)
            {
                _securityEventLogger.LogPasswordChangeSuccess(user.Id, user.Email);
            }
            else
            {
                var errorMessages = string.Join("; ", result.Errors.Select(e => e.Description));
                _securityEventLogger.LogPasswordChangeFailed(email, errorMessages);
            }

            return result;
        }

        // Admin operation WITHOUT the guards the UI version has (self, last admin),
        // without audit, and without a security stamp update. Dangerous if ever exposed.
        public async Task<UserResultDto> UpdateUserAsync(string userId, UserDto userDto)
        {
            var user = await _userManager.FindByIdAsync(userId);
            if (user == null)
            {
                return new UserResultDto { Success = false, Errors = new[] { "User not found." } };
            }

            var errors = new List<string>();

            if (user.Email != userDto.Email)
            {
                var existingEmail = await _userManager.FindByEmailAsync(userDto.Email);
                if (existingEmail != null && existingEmail.Id != userId)
                    errors.Add("Email:Email is already in use by another user.");
            }

            if (user.Phone != userDto.Phone)
            {
                var existingPhone = _userManager.Users.FirstOrDefault(u => u.Phone == userDto.Phone && u.Id != userId);
                if (existingPhone != null)
                    errors.Add("Phone:Phone number is already in use by another user.");
            }

            if (errors.Any())
            {
                return new UserResultDto { Success = false, Errors = errors };
            }

            user.FirstName = userDto.FirstName;
            user.LastName = userDto.LastName;
            user.Phone = userDto.Phone;
            user.Email = userDto.Email;
            user.UserName = userDto.Email;
            user.NotifyByEmail = userDto.NotifyByEmail;
            user.NotifyBySms = userDto.NotifyBySms;
            user.NotifyShipmentStatusUpdates = userDto.NotifyShipmentStatusUpdates;
            user.NotifyMarketing = userDto.NotifyMarketing;
            user.DefaultCountryId = userDto.DefaultCountryId;
            user.DefaultCityId = userDto.DefaultCityId;
            user.DefaultCarrierId = userDto.DefaultCarrierId;
            user.DefaultShippingPackageId = userDto.DefaultShippingPackageId;
            user.DefaultShippingTypeId = userDto.DefaultShippingTypeId;

            var result = await _userManager.UpdateAsync(user);

            return result.Succeeded
                ? new UserResultDto { Success = true }
                : new UserResultDto { Success = false, Errors = result.Errors.Select(e => e.Description) };
        }

        // Same warning as UpdateUserAsync: no guards, no audit, no security stamp update
        public async Task<IdentityResult> ChangeUserRoleAsync(string userId, string newRole)
        {
            var user = await _userManager.FindByIdAsync(userId);
            if (user == null)
            {
                return IdentityResult.Failed(new IdentityError { Description = "User not found." });
            }

            var currentRoles = await _userManager.GetRolesAsync(user);
            if (currentRoles.Any())
            {
                var removeResult = await _userManager.RemoveFromRolesAsync(user, currentRoles);
                if (!removeResult.Succeeded)
                {
                    return removeResult;
                }
            }

            return await _userManager.AddToRoleAsync(user, newRole);
        }

        private string? GetClientIpAddress() =>
        _httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

        // The audit is a record of something that already happened. If writing it fails,
        // the user's password reset must not be reported as failed, so we only log the error.
        private async Task TryAuditAsync(string userId, string action, string initiatedBy, string reason)
        {
            try
            {
                await _auditService.LogAccountActionAsync(
                    userId: userId,
                    action: action,
                    initiatedBy: initiatedBy,
                    reason: reason,
                    ipAddress: GetClientIpAddress());
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to write account audit entry {Action} for {UserId}", action, userId);
            }
        }
        //private string? GetClientIpAddress()
        //{
        //    try
        //    {
        //        var httpContext = _httpContextAccessor.HttpContext;
        //        if (httpContext?.Connection?.RemoteIpAddress != null)
        //        {
        //            return httpContext.Connection.RemoteIpAddress.ToString();
        //        }
        //        return null;
        //    }
        //    catch
        //    {
        //        return null;
        //    }
        //}

        #endregion
    }
}

























//using Business.Contracts;
//using Business.Contracts.Logging;
//using Business.DTOS;
//using DataAccessLayer.Models;
//using DataAccessLayer.UserModels;
//using Microsoft.AspNetCore.Identity;
//using Microsoft.AspNetCore.Identity.UI.Services;
//using Microsoft.AspNetCore.WebUtilities;
//using Microsoft.EntityFrameworkCore;
//using System.Security.Claims;
//using System.Text;
//using System.Text.Json;
//using static System.Runtime.InteropServices.JavaScript.JSType;


//namespace WebApi.Services 
//{
//    /// <summary>
//    /// WebApi-side user authentication service for JWT token-based authentication.
//    /// This implementation validates user credentials and is used by AuthController
//    /// to authenticate API requests. It is SEPARATE from UI's UserService, which
//    /// handles cookie-based authentication for Razor Pages.
//    /// 
//    /// ARCHITECTURE NOTE:
//    /// - WebApi Project: Uses THIS service → Validates credentials for JWT token generation
//    /// - UI Project: Uses its own UserService → Cookie authentication via SignInManager
//    /// Both implement IUserService but serve completely different authentication flows:
//    ///   • UI UserService: Signs in users with cookies for browser-based navigation
//    ///   • WebApi UserService: Validates credentials so AuthController can generate JWT tokens
//    /// 
//    /// AUTHENTICATION FLOW:
//    /// 1. UI calls WebApi /api/auth/login with email/password
//    /// 2. AuthController calls THIS service's LoginAsync() to validate credentials
//    /// 3. If valid, AuthController generates JWT access token + refresh token
//    /// 4. UI stores access token in claims and refresh token in HttpOnly cookie
//    /// 5. Subsequent API calls from UI include the JWT access token in Authorization header
//    /// </summary>
//    public class UserService : IWebApiUserService
//    {
//        private readonly UserManager<ApplicationUser> _userManager;
//        private readonly SignInManager<ApplicationUser> _signInManager;
//        private readonly IHttpContextAccessor _httpContextAccessor;
//        private readonly IRefreshTokenRetriver _refreshTokenRetriver;
//        private readonly TokenService _tokenService;
//        private readonly ILogger<UserService> _logger;
//        private readonly ISecurityEventLogger _securityEventLogger;

//        private readonly Business.Contracts.IEmailSender _emailSender;



//        public UserService(UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager, 
//            IRefreshTokenRetriver _refreshTokenRetriver,
//            IHttpContextAccessor httpContextAccessor,
//            TokenService tokenService, ILogger<UserService> logger,
//            ISecurityEventLogger securityEventLogger,
//            Business.Contracts.IEmailSender emailSender
//            )
//        {
//            _userManager = userManager;
//            _signInManager = signInManager;
//            _httpContextAccessor = httpContextAccessor;
//            this._refreshTokenRetriver = _refreshTokenRetriver;
//            _tokenService = tokenService;
//            _logger = logger;
//            _securityEventLogger = securityEventLogger;
//            _emailSender = emailSender;
//        }


//        public async Task<UserResultDto> LoginAsync(LoginDto loginDto)
//        {
//            var user = await _userManager.FindByEmailAsync(loginDto.Email);
//            if (user == null)
//            {
//                // 🔒 Log failed login: user not found
//               await _securityEventLogger.LogFailedLogin(loginDto.Email, "User not found");
//                return new UserResultDto
//                {
//                    Success = false,
//                    Errors = new[] { "Invalid email or password" }
//                };
//            }

//            // 👇 Paste right here, before any password check:
//            if (user.IsDeactivated)
//                return new UserResultDto { Success = false, Errors = new[] { "Invalid credentials" } };




//            // ✅ STEP 1: Check lockout BEFORE password validation
//            if (await _userManager.IsLockedOutAsync(user))
//            {
//                var lockoutEnd = await _userManager.GetLockoutEndDateAsync(user);

//                // 🔒 Log account lockout
//               await _securityEventLogger.LogAccountLockout(user.Id, user.Email, lockoutEnd);
//                return new UserResultDto
//                {
//                    Success = false,
//                    IsLockedOut = true, // ✅ Add this property to LoginResult
//                    LockoutEnd = lockoutEnd,
//                    Errors = new[]
//                    {
//                        //$"Account locked until {lockoutEnd?.LocalDateTime:yyyy-MM-dd HH:mm:ss}. Please try again later."
//                        $"Account locked due to multiple failed attempts. Contact your admin "
//                    }
//                };
//            }

//            // ✅ STEP 2: Validate password
//            var isPasswordValid = await _userManager.CheckPasswordAsync(user, loginDto.Password);

//            if (!isPasswordValid)
//            {
//                // ✅ STEP 3: Record failed attempt (Identity auto-locks after 5 attempts)
//                await _userManager.AccessFailedAsync(user);

//                // 🔒 Log failed login: invalid password
//               await _securityEventLogger.LogFailedLogin(loginDto.Email, "Invalid password");

//                // Check if account just got locked
//                if (await _userManager.IsLockedOutAsync(user))
//                {
//                    var lockoutEnd = await _userManager.GetLockoutEndDateAsync(user);
//                    // 🔒 Log account lockout (triggered by invalid password)
//                   await _securityEventLogger.LogAccountLockout(user.Id, user.Email, lockoutEnd);

//                    return new UserResultDto
//                    {
//                        Success = false,
//                        IsLockedOut = true,
//                        LockoutEnd = lockoutEnd,
//                        Errors = new[]
//                        {
//                            //$"Account locked due to multiple failed attempts. Locked until {lockoutEnd?.LocalDateTime:yyyy-MM-dd HH:mm:ss}."
//                            $"Account locked due to multiple failed attempts. Contact your admin "
//                        }
//                    };
//                }

//                // Return generic error (don't reveal remaining attempts for security)
//                return new UserResultDto
//                {
//                    Success = false,
//                    Errors = new[] { "Invalid email or password" }
//                };
//            }



//            // ✅ STEP 4: Reset failed login count on successful authentication
//            await _userManager.ResetAccessFailedCountAsync(user);

//            // 🔒 Log successful login
//            _securityEventLogger.LogSuccessfulLogin(user.Id, user.Email);

//            return new UserResultDto { Success = true };
//        }


//        public async Task LogoutAsync()
//        {
//            await _signInManager.SignOutAsync();
//        }

//        public async Task<UserResultDto> RegisterAsync(UserDto userDto, Business.Contracts.IEmailSender emailSender, string uiBaseUrl = "https://localhost:7065")
//        {
//            var errors = new List<string>();

//            // ✅ STEP 1: Validate ConfirmPassword
//            if (string.IsNullOrEmpty(userDto.Password))
//            {
//                errors.Add("Password is required");
//            }

//            if (string.IsNullOrEmpty(userDto.ConfirmPassword))
//            {
//                errors.Add("Confirm password is required");
//            }

//            if (userDto.Password != userDto.ConfirmPassword)
//            {
//                errors.Add("Password and confirmation password do not match");
//            }

//            // ✅ STEP 2: Check if email already exists
//            var existingEmail = await _userManager.FindByEmailAsync(userDto.Email);
//            if (existingEmail != null)
//            {
//                errors.Add("Email is already in use");
//            }

//            // ✅ Check username, phone, etc...
//            var existingUserName = await _userManager.FindByNameAsync(userDto.Email);
//            if (existingUserName != null && existingUserName.Id != existingEmail?.Id)
//            {
//                errors.Add("Username is already in use");
//            }

//            if (!string.IsNullOrEmpty(userDto.Phone))
//            {
//                var existingPhone = await _userManager.Users
//                    .FirstOrDefaultAsync(u => u.Phone == userDto.Phone);
//                if (existingPhone != null)
//                {
//                    errors.Add("Phone number is already in use");
//                }
//            }

//            // ✅ Return early if validation failed
//            if (errors.Any())
//            {
//                _securityEventLogger.LogRegistrationFailed(userDto.Email, string.Join("; ", errors));
//                return new UserResultDto { Success = false, Errors = errors };
//            }

//            try
//            {
//                _logger.LogInformation("Attempting to register user: {Email}", userDto.Email);

//                var user = new ApplicationUser
//                {
//                    UserName = userDto.Email,
//                    Email = userDto.Email,
//                    FirstName = userDto.FirstName,
//                    LastName = userDto.LastName,
//                    Phone = userDto.Phone,
//                    EmailConfirmed = false
//                };

//                var result = await _userManager.CreateAsync(user, userDto.Password);

//                if (result.Succeeded)
//                {
//                    // ✅ Assign role
//                    var roleResult = await _userManager.AddToRoleAsync(user, "User");

//                    if (roleResult.Succeeded)
//                    {
//                        // ✅ STEP 5: Generate email confirmation token
//                        try
//                        {
//                            var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);

//                            var uiResetPasswordUrl = $"{uiBaseUrl.TrimEnd('/')}/Account/ConfirmEmail";
//                            var confirmationLink = QueryHelpers.AddQueryString(
//                                uiResetPasswordUrl,
//                                new Dictionary<string, string?>
//                                {
//                                    ["userId"] = user.Id,
//                                    ["token"] = token
//                                });

//                            var subject = "Confirm your email - MyShipping";
//                            var body = $@"
//                        <p>Hi {user.UserName ?? user.Email},</p>
//                        <p>Please confirm your email address by clicking the link below:</p>
//                        <p><a href='{confirmationLink}'>Confirm Email</a></p>
//                        <p>If you did not create this account, please ignore this email.</p>";

//                            // ✅ Send confirmation email
//                            await emailSender.SendEmailAsync(userDto.Email, subject, body);

//                            // 🔒 Log successful registration AND email sent
//                            _securityEventLogger.LogRegistrationSuccess(user.Id, user.Email);
//                        }
//                        catch (Exception ex)
//                        {
//                            _logger.LogError(ex, "Failed to send confirmation email to {Email}", userDto.Email);

//                            // ⚠️ Registration succeeded but email failed - log it
//                            _securityEventLogger.LogRegistrationFailed(userDto.Email,
//                                $"Email confirmation send failed: {ex.Message}");

//                            // Still return success - user account was created
//                            return new UserResultDto
//                            {
//                                Success = true,
//                                Errors = new List<string> { "Registration successful but confirmation email failed to send. Please contact support." }
//                            };
//                        }

//                        return new UserResultDto
//                        {
//                            Success = true,
//                            Errors = new List<string> { "Registration successful. Please check your email to confirm your account." }
//                        };
//                    }
//                    else
//                    {
//                        _logger.LogWarning("Registration succeeded but role assignment failed for {Email}", userDto.Email);
//                        _securityEventLogger.LogRegistrationFailed(userDto.Email,
//                            $"Role assignment failed: {string.Join("; ", roleResult.Errors.Select(e => e.Description))}");

//                        return new UserResultDto
//                        {
//                            Success = false,
//                            Errors = roleResult.Errors.Select(e => e.Description).ToList()
//                        };
//                    }
//                }

//                _logger.LogWarning("Registration failed for {Email}: {Errors}",
//                    userDto.Email, string.Join(", ", result.Errors.Select(e => e.Description)));

//                _securityEventLogger.LogRegistrationFailed(userDto.Email,
//                    string.Join("; ", result.Errors.Select(e => e.Description)));

//                return new UserResultDto
//                {
//                    Success = false,
//                    Errors = result.Errors.Select(e => e.Description).ToList()
//                };
//            }
//            catch (Exception ex)
//            {
//                _logger.LogError(ex, "Exception during registration for {Email}", userDto.Email);
//                _securityEventLogger.LogRegistrationFailed(userDto.Email, $"Exception: {ex.Message}");

//                return new UserResultDto
//                {
//                    Success = false,
//                    Errors = new List<string> { "An error occurred during registration. Please try again." }
//                };
//            }
//        }

//        public async Task<UserDto> GetUserByIdAsync(string userid)
//        {
//            var user = await _userManager.FindByIdAsync(userid);
//            if (user == null) return null;

//            var roles = await _userManager.GetRolesAsync(user);

//            return new UserDto
//            {
//                Id = Guid.Parse(user.Id),
//                Email = user.Email ?? string.Empty,
//                FirstName = user.FirstName ?? string.Empty,
//                LastName = user.LastName ?? string.Empty,
//                Phone = user.Phone ?? string.Empty,
//                Role = roles.FirstOrDefault() ?? "User"
//            };
//        }

//        public async Task<IEnumerable<UserDto>> GetAllUsersAsync()
//        {
//            var users = await _userManager.Users.ToListAsync();
//            var userDtos = new List<UserDto>();

//            foreach (var user in users)
//            {
//                var roles = await _userManager.GetRolesAsync(user);
//                var isLocked = await _userManager.IsLockedOutAsync(user);

//                userDtos.Add(new UserDto
//                {
//                    Id = Guid.Parse(user.Id),
//                    Email = user.Email ?? string.Empty,
//                    FirstName = user.FirstName ?? string.Empty,
//                    LastName = user.LastName ?? string.Empty,
//                    Phone = user.Phone ?? string.Empty,
//                    Role = roles.FirstOrDefault() ?? "User",
//                    NotifyByEmail = user.NotifyByEmail,
//                    NotifyBySms = user.NotifyBySms,
//                    NotifyShipmentStatusUpdates = user.NotifyShipmentStatusUpdates,
//                    NotifyMarketing = user.NotifyMarketing,
//                    DefaultCountryId = user.DefaultCountryId,
//                    DefaultCityId = user.DefaultCityId,
//                    DefaultCarrierId = user.DefaultCarrierId,
//                    DefaultShippingPackageId = user.DefaultShippingPackageId,
//                    DefaultShippingTypeId = user.DefaultShippingTypeId,
//                    IsLockedOut = isLocked
//                });
//            }

//            return userDtos;
//        }

//        public Guid GetLoggedInUser()
//        {
//            var httpContext = _httpContextAccessor.HttpContext;
//            var userIdClaim = httpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier);

//            // If the JWT was validated and contains the user id claim, return it
//            if (!string.IsNullOrEmpty(userIdClaim) && Guid.TryParse(userIdClaim, out var userGuid))
//            {
//                return userGuid;
//            }

//            // Optional fallback: explicitly read a refresh token (cookie or header) and resolve the user
//            var refreshToken = httpContext?.Request?.Cookies["RefreshToken"]
//                               ?? httpContext?.Request?.Headers["X-Refresh-Token"].FirstOrDefault();

//            if (!string.IsNullOrEmpty(refreshToken) && _refreshTokenRetriver != null)
//            {
//                // Await the task to get the actual RefreshTokenDto object
//                var refreshTokenDataTask = _refreshTokenRetriver.GetByToken(refreshToken);
//                var refreshTokenData = refreshTokenDataTask is Task<RefreshTokenDto> task
//                    ? task.GetAwaiter().GetResult()
//                    : null;

//                if (refreshTokenData != null && Guid.TryParse(refreshTokenData.UserId, out var refreshUserGuid))
//                    return refreshUserGuid;
//            }

//            // No authenticated user found — caller should map this to 401 Unauthorized
//            throw new InvalidOperationException("User ID not found in claims. User might not be authenticated.");
//        }

//        public async Task<Guid> GetLoggedInUserAsync()
//        {
//            var httpContext = _httpContextAccessor.HttpContext;

//            // Normal path: the validated JWT carries the user id
//            var userIdClaim = httpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier);
//            if (Guid.TryParse(userIdClaim, out var userGuid))
//            {
//                return userGuid;
//            }

//            // Fallback: identify the user from the refresh token
//            var refreshToken = httpContext?.Request?.Cookies["RefreshToken"]
//                               ?? httpContext?.Request?.Headers["X-Refresh-Token"].FirstOrDefault();

//            if (!string.IsNullOrEmpty(refreshToken) && _refreshTokenRetriver != null)
//            {
//                var data = _refreshTokenRetriver.GetByToken(refreshToken).GetAwaiter().GetResult();

//                // Only an ACTIVE, unexpired token may identify the user
//                if (data is { CurrentState: 1 }
//                    && data.Expires > DateTime.UtcNow
//                    && Guid.TryParse(data.UserId, out var refreshUserGuid))
//                {
//                    return refreshUserGuid;
//                }
//            }

//            // No authenticated user found; the caller should map this to 401 Unauthorized
//            throw new InvalidOperationException("User ID not found in claims. User might not be authenticated.");
//        }

//        public async Task<UserDto> GetUserByEmailAsync(string email)
//        {
//            var user = await _userManager.FindByEmailAsync(email);
//            if (user == null) return null;

//            return new UserDto
//            {
//                Id = Guid.Parse(user.Id),
//                Email = user.Email,
//                FirstName = user.FirstName ?? string.Empty,
//                LastName = user.LastName ?? string.Empty,
//                Phone = user.Phone ?? string.Empty,
//                NotifyByEmail = user.NotifyByEmail,
//                NotifyBySms = user.NotifyBySms,
//                NotifyShipmentStatusUpdates = user.NotifyShipmentStatusUpdates,
//                NotifyMarketing = user.NotifyMarketing,
//                DefaultCountryId = user.DefaultCountryId,
//                DefaultCityId = user.DefaultCityId,
//                DefaultCarrierId = user.DefaultCarrierId,
//                DefaultShippingPackageId = user.DefaultShippingPackageId,
//                DefaultShippingTypeId = user.DefaultShippingTypeId,

//            };
//        }


//        public async Task<ApplicationUser> FindByEmailAsync(string email)
//        {
//            return await _userManager.FindByEmailAsync(email);
//        }


//        public async Task<string> GeneratePasswordResetTokenAsync(ApplicationUser user)
//        {
//            return await _userManager.GeneratePasswordResetTokenAsync(user);
//        }


//        public async Task<IdentityResult> ResetPasswordAsync(string email, string token, string newPassword)
//        {
//            var user = await _userManager.FindByEmailAsync(email);
//            if (user == null)
//            {
//                // 🔒 Log password reset failure: user not found
//                _securityEventLogger.LogPasswordResetFailed(email, "User not found");

//                // Return a generic failed result to avoid revealing whether the email exists
//                return IdentityResult.Failed(new IdentityError { Description = "Unable to reset password." });
//            }

//            var result = await _userManager.ResetPasswordAsync(user, token, newPassword);

//            // 🔒 Log success or failure
//            if (result.Succeeded)
//            {
//                _securityEventLogger.LogPasswordResetSuccess(user.Id, user.Email);
//            }
//            else
//            {
//                var errorMessages = string.Join("; ", result.Errors.Select(e => e.Description));
//                _securityEventLogger.LogPasswordResetFailed(email, errorMessages);
//            }

//            return result;
//        }

//        public async Task<IdentityResult> ConfirmEmailAsync(string userId, string token, Business.Contracts.IEmailSender emailSender)
//        {
//            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(token))
//            {
//                // 🔒 Log invalid request
//                _securityEventLogger.LogEmailConfirmationFailed(userId ?? "unknown", "Missing userId or token");
//                return IdentityResult.Failed(new IdentityError { Description = "Invalid confirmation request" });
//            }

//            var user = await _userManager.FindByIdAsync(userId);
//            if (user == null)
//            {
//                // 🔒 Log attempt for non-existent user
//                _securityEventLogger.LogEmailConfirmationFailed(userId, "User not found");
//                return IdentityResult.Failed(new IdentityError { Description = "User not found" });
//            }

//            var result = await _userManager.ConfirmEmailAsync(user, token);

//            if (result.Succeeded)
//            {
//                // ✅ Send welcome email (best-effort, doesn't block success)
//                try
//                {
//                    var welcomeSubject = "Welcome to MyShipping";
//                    var welcomeBody = $"<p>Hi {user.UserName ?? user.Email},</p><p>Your email has been confirmed successfully. You can now log in.</p>";
//                    await emailSender.SendEmailAsync(user.Email, welcomeSubject, welcomeBody);
//                }
//                catch (Exception ex)
//                {
//                    _logger.LogError(ex, "Failed to send welcome email to {Email}", user.Email);
//                    // Don't throw - email confirmation already succeeded
//                }

//                // 🔒 Log successful email confirmation
//                _securityEventLogger.LogEmailConfirmed(user.Id, user.Email);
//            }
//            else
//            {
//                // 🔒 Log confirmation failure
//                var errorMessages = string.Join("; ", result.Errors.Select(e => e.Description));
//                _securityEventLogger.LogEmailConfirmationFailed(user.Id, errorMessages);
//            }

//            return result;
//        }

//        public async Task<IdentityResult> ChangePasswordAsync(string email, string currentPassword, string newPassword)
//        {
//            var user = await _userManager.FindByEmailAsync(email);
//            if (user == null)
//            {
//                // 🔒 Log password change attempt for non-existent user
//                _securityEventLogger.LogPasswordChangeFailed(email, "User not found");
//                return IdentityResult.Failed(new IdentityError { Description = "Unable to change password." });
//            }

//            var result = await _userManager.ChangePasswordAsync(user, currentPassword, newPassword);

//            // 🔒 Log success or failure
//            if (result.Succeeded)
//            {
//                _securityEventLogger.LogPasswordChangeSuccess(user.Id, user.Email);
//            }
//            else
//            {
//                var errorMessages = string.Join("; ", result.Errors.Select(e => e.Description));
//                _securityEventLogger.LogPasswordChangeFailed(email, errorMessages);
//            }

//            return result;
//        }


//        public async Task ForgotPasswordAsync(string email, string uiResetPasswordUrl)
//        {
//            var user = await _userManager.FindByEmailAsync(email);

//            if (user != null)
//            {
//                try
//                {
//                    // ✅ Generate single-use, time-limited reset token
//                    var token = await _userManager.GeneratePasswordResetTokenAsync(user);

//                    // ✅ Build reset link with token and email
//                    var resetLink = QueryHelpers.AddQueryString(
//                        uiResetPasswordUrl,
//                        new Dictionary<string, string?>
//                        {
//                            ["email"] = email,
//                            ["token"] = token
//                        });

//                    var subject = "Reset your password";
//                    var body = $@"
//                <p>We received a request to reset your password.</p>
//                <p><a href='{resetLink}'>Click here to reset your password</a></p>
//                <p>If you did not request this, please ignore this email.</p>";

//                    try
//                    {
//                        // ✅ Send email (async, graceful failure)
//                        await _emailSender.SendEmailAsync(email, subject, body);

//                        // 🔒 Log successful password reset request
//                        _securityEventLogger.LogPasswordResetRequested(email);
//                    }
//                    catch (Exception ex)
//                    {
//                        _logger.LogError(ex, "Failed to send password reset email to {Email}", email);

//                        // 🔒 Log email failure but don't throw (prevents client knowing email failed)
//                        _securityEventLogger.LogPasswordResetFailed(email, $"Email send failed: {ex.Message}");
//                    }
//                }
//                catch (Exception ex)
//                {
//                    _logger.LogError(ex, "Exception during forgot password processing for {Email}", email);

//                    // 🔒 Log token generation or other unexpected failures
//                    _securityEventLogger.LogPasswordResetFailed(email, $"Exception: {ex.Message}");
//                }
//            }
//            else
//            {
//                // 🔒 Log password reset attempt for non-existent user (security audit)
//                _securityEventLogger.LogPasswordResetFailed(email, "User not found");
//            }

//            // Note: Always complete successfully from caller's perspective (prevents username enumeration)
//        }


//        public async Task<UserResultDto> UpdateUserAsync(string userId, UserDto userDto)
//        {
//            var user = await _userManager.FindByIdAsync(userId);
//            if (user == null)
//            {
//                return new UserResultDto
//                {
//                    Success = false,
//                    Errors = new[] { "User not found." }
//                };
//            }

//            var errors = new List<string>();

//            // Check if new email is already in use by another user
//            if (user.Email != userDto.Email)
//            {
//                var existingEmail = await _userManager.FindByEmailAsync(userDto.Email);
//                if (existingEmail != null && existingEmail.Id != userId)
//                    errors.Add("Email:Email is already in use by another user.");
//            }

//            // Check if new phone is already in use by another user
//            if (user.Phone != userDto.Phone)
//            {
//                var existingPhone = _userManager.Users.FirstOrDefault(u => u.Phone == userDto.Phone && u.Id != userId);
//                if (existingPhone != null)
//                    errors.Add("Phone:Phone number is already in use by another user.");
//            }

//            if (errors.Any())
//            {
//                return new UserResultDto
//                {
//                    Success = false,
//                    Errors = errors
//                };
//            }

//            // Update user properties
//            user.FirstName = userDto.FirstName;
//            user.LastName = userDto.LastName;
//            user.Phone = userDto.Phone;
//            user.Email = userDto.Email;
//            user.UserName = userDto.Email;
//            user.NotifyByEmail = userDto.NotifyByEmail;
//            user.NotifyBySms = userDto.NotifyBySms;
//            user.NotifyShipmentStatusUpdates = userDto.NotifyShipmentStatusUpdates;
//            user.NotifyMarketing = userDto.NotifyMarketing;
//            user.DefaultCountryId = userDto.DefaultCountryId;
//            user.DefaultCityId = userDto.DefaultCityId;
//            user.DefaultCarrierId = userDto.DefaultCarrierId;
//            user.DefaultShippingPackageId = userDto.DefaultShippingPackageId;
//            user.DefaultShippingTypeId = userDto.DefaultShippingTypeId;


//            var result = await _userManager.UpdateAsync(user);

//            if (!result.Succeeded)
//            {
//                return new UserResultDto
//                {
//                    Success = false,
//                    Errors = result.Errors?.Select(e => e.Description)
//                };
//            }

//            return new UserResultDto { Success = true };
//        }



//        public async Task<IdentityResult> ChangeUserRoleAsync(string userId, string newRole)
//        {
//            var user = await _userManager.FindByIdAsync(userId);
//            if (user == null)
//            {
//                return IdentityResult.Failed(new IdentityError { Description = "User not found." });
//            }

//            // Get current roles and remove them
//            var currentRoles = await _userManager.GetRolesAsync(user);
//            if (currentRoles.Any())
//            {
//                var removeResult = await _userManager.RemoveFromRolesAsync(user, currentRoles);
//                if (!removeResult.Succeeded)
//                {
//                    return removeResult;
//                }
//            }

//            // Add the new role
//            var addResult = await _userManager.AddToRoleAsync(user, newRole);
//            return addResult;
//        }

//        public async Task<(Claim[] Claims, UserDto User)> GetClaimsAsync(string email)
//        {
//            var user = await GetUserByEmailAsync(email);
//            var claims = new[]
//            {
//                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),  // ✅ User ID for authorization
//                new Claim(ClaimTypes.Name, user.Email),
//                new Claim(ClaimTypes.Email, user.Email),  // ✅ Email claim
//                new Claim(ClaimTypes.Role, user.Role ?? "User")  // ✅ Role for role-based authorization
//            };
//            return (claims, user);
//        }


//        public async Task<Claim[]> GetClaimsByIdAsync(string userId)
//        {
//            var user = await _userManager.FindByIdAsync(userId)
//                ?? throw new InvalidOperationException("User not found.");

//            // Always read the CURRENT roles from the database
//            var roles = await _userManager.GetRolesAsync(user);

//            var claims = new List<Claim>
//        {
//            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
//            new Claim(ClaimTypes.Name, user.Email!),
//            new Claim(ClaimTypes.Email, user.Email!)
//        };

//            claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));

//            // Keep your previous behaviour for accounts with no role

//            if (roles.Count == 0)
//            {
//                claims.Add(new Claim(ClaimTypes.Role, "User"));
//            }
//            return claims.ToArray();
//        }
//        public async Task<string?> GetUserDisplayNameAsync(Guid? userId)
//        {
//            if (!userId.HasValue) return null;

//            var user = await _userManager.FindByIdAsync(userId.Value.ToString());
//            if (user == null) return null;

//            var fullName = $"{user.FirstName} {user.LastName}".Trim();
//            return !string.IsNullOrWhiteSpace(fullName) ? fullName : user.UserName;
//        }

//        public async Task<Dictionary<Guid, string>> GetUserDisplayNamesAsync(IEnumerable<Guid?> userIds)
//        {
//            var validIds = userIds.Where(x => x.HasValue).Select(x => x.Value).Distinct().ToList();
//            if (!validIds.Any()) return new Dictionary<Guid, string>();

//            var strIds = validIds.Select(id => id.ToString()).ToList();

//            var users = await _userManager.Users
//                .Where(u => strIds.Contains(u.Id))
//                .Select(u => new
//                {
//                    u.Id,
//                    DisplayName = !string.IsNullOrWhiteSpace(u.FirstName + " " + u.LastName)
//                        ? (u.FirstName + " " + u.LastName).Trim()
//                        : u.UserName
//                })
//                .ToDictionaryAsync(u => Guid.Parse(u.Id), u => u.DisplayName);

//            return users;
//        }

//        public async Task<bool> IsAccountUsableAsync(string userId)
//        {
//            var user = await _userManager.FindByIdAsync(userId);
//            return user != null && !user.IsDeactivated && !await _userManager.IsLockedOutAsync(user);
//        }

//    }
//}


