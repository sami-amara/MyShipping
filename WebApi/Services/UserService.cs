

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

            if (!user.EmailConfirmed)
            {
                await _securityEventLogger.LogFailedLogin(loginDto.Email, "Email not confirmed");
                return new UserResultDto
                {
                    Success = false,
                    EmailNotConfirmed = true,
                    Errors = new[] { "Please confirm your email address before logging in." }
                };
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






