
using Business.Constants;
using Business.Contracts;
using Business.Contracts.Logging;
using Business.DTOS;
using Business.Services;
using DataAccessLayer.Model;
using DataAccessLayer.UserModels;
using Domains;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

namespace UI.Services
{
    /// <summary>
    /// UI-side user service: cookie-based sign-in with ASP.NET Core Identity (SignInManager),
    /// account administration (lock, role change, deactivate, reactivate) and the account audit trail.
    /// It is separate from the WebApi's UserService, which issues JWT tokens.
    /// </summary>
    public class UserService : IUIUserService
    {
        private const string ReactivationTokenPurpose = "ReactivateAccount";

        private static readonly string[] AssignableRoles =
        {
            RoleNames.Admin, RoleNames.Reviewer, RoleNames.Operation, RoleNames.OperationManager, RoleNames.User
        };

        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly ILogger<UserService> _logger;
        private readonly AccountAuditService _auditService;
        private readonly Business.Contracts.IEmailSender _emailSender;
        private readonly ISecurityEventLogger _securityEventLogger;

        public UserService(
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            IHttpContextAccessor httpContextAccessor,
            ILogger<UserService> logger,
            AccountAuditService auditService,
            ISecurityEventLogger securityEventLogger,
            Business.Contracts.IEmailSender emailSender)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _httpContextAccessor = httpContextAccessor;
            _logger = logger;
            _auditService = auditService;
            _securityEventLogger = securityEventLogger;
            _emailSender = emailSender;
        }

        // ═══════════════════════════════════════════════════════════════
        // Login / logout
        // ═══════════════════════════════════════════════════════════════

        /// <summary>
        /// Validates the credentials with Identity (password, lockout, deactivated state).
        /// A deactivated account gets a reactivation code, but only after the password is verified,
        /// so the form cannot be used to discover which emails have (deactivated) accounts.
        /// Every outcome is written to the account audit trail.
        /// The final login cookie is created later by AccountController, after it obtains the JWT.
        /// </summary>
        public async Task<UserResultDto> LoginAsync(LoginDto model)
        {
            var user = await _userManager.FindByEmailAsync(model.Email);
            if (user == null)
            {
                await _securityEventLogger.LogFailedLogin(model.Email, "Invalid credentials");
                return new UserResultDto { Success = false, Errors = new[] { "Email:Invalid credentials" } };
            }

            if (user.IsDeactivated)
            {
                var passwordCheck = await _signInManager.CheckPasswordSignInAsync(user, model.Password, lockoutOnFailure: false);
                if (passwordCheck.Succeeded)
                {
                    await SendReactivationCodeAsync(user);
                    return new UserResultDto { Success = false, ReactivationCodeSent = true };
                }
                // Wrong password or locked out: fall through, the normal sign-in below handles and logs it.
            }

            var result = await _signInManager.PasswordSignInAsync(model.Email, model.Password, model.RememberMe, lockoutOnFailure: true);
            if (result.Succeeded)
            {
                // The password is correct here, so telling the real owner about the unconfirmed email is safe.
                if (!user.EmailConfirmed)
                {
                    // PasswordSignInAsync already issued the Identity cookie, so remove it
                    await _signInManager.SignOutAsync();
                    await _securityEventLogger.LogFailedLogin(model.Email, "Email not confirmed");

                    return new UserResultDto
                    {
                        Success = false,
                        EmailNotConfirmed = true,
                        Errors = new[] { "Email:Please confirm your email address before logging in." }
                    };
                }

                await AuditAsync(user.Id, AuditActions.SuccessfulLogin, model.Email);
                return new UserResultDto { Success = true };
            }
            //if (result.Succeeded)
            //{
            //    await AuditAsync(user.Id, AuditActions.SuccessfulLogin, model.Email);
            //    return new UserResultDto { Success = true };
            //}

            if (result.IsLockedOut)
            {
                return await BuildLockedOutResultAsync(model);
            }

            await AuditAsync(user.Id, AuditActions.FailedLoginInvalidPassword, model.Email);
            await _securityEventLogger.LogFailedLogin(model.Email, "Invalid credentials");

            return new UserResultDto { Success = false, Errors = new[] { "Password:Invalid credentials" } };
        }

        private async Task<UserResultDto> BuildLockedOutResultAsync(LoginDto model)
        {
            var user = (await _userManager.FindByEmailAsync(model.Email))!;

            // Admin locks last 100 years, temporary lockouts a few minutes
            var isAdminLock = user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow.AddHours(1);

            await AuditAsync(
                user.Id,
                AuditActions.FailedLoginLockedOut,
                model.Email,
                isAdminLock ? "Admin lockout" : "Temporary lockout after failed attempts");

            await _securityEventLogger.LogFailedLogin(model.Email, isAdminLock ? "Admin lockout" : "Account temporarily locked");

            // Identity reports "locked out" before it checks the password. The specific message is shown
            // only when the password is correct, so the form cannot be used to find locked accounts.
            string error;
            if (await _userManager.CheckPasswordAsync(user, model.Password))
            {
                var minutes = Math.Max(1, (int)Math.Ceiling((user.LockoutEnd!.Value - DateTimeOffset.UtcNow).TotalMinutes));
                error = isAdminLock
                    ? "Email:This account has been locked by an administrator. Please contact support."
                    : $"Email:Too many failed attempts. Please try again in {minutes} minute(s).";
            }
            else
            {
                error = "Password:Invalid credentials";
            }

            return new UserResultDto
            {
                Success = false,
                IsLockedOut = true,
                IsAdminLocked = isAdminLock,
                LockoutEnd = user.LockoutEnd,
                Errors = new[] { error }
            };
        }

        public async Task LogoutAsync()
        {
            await _signInManager.SignOutAsync();
        }

        public async Task<ClaimsPrincipal> CreateLoginPrincipalAsync(string email, string accessToken)
        {
            var user = await _userManager.FindByEmailAsync(email)
                ?? throw new InvalidOperationException("User not found.");

            // Includes the user id, name, roles and the security stamp claim
            var principal = await _signInManager.CreateUserPrincipalAsync(user);
            ((ClaimsIdentity)principal.Identity!).AddClaim(new Claim("AccessToken", accessToken));
            return principal;
        }

        // ═══════════════════════════════════════════════════════════════
        // Reactivation by email code
        // ═══════════════════════════════════════════════════════════════

        /// <summary>
        /// Emails a 6-digit code. Identity's email token provider derives it from the user's security stamp,
        /// so nothing is stored in the database, it expires on its own (a few minutes) and
        /// it stops working as soon as the stamp changes (we change it after a successful use).
        /// </summary>
        private async Task SendReactivationCodeAsync(ApplicationUser user)
        {
            var code = await _userManager.GenerateUserTokenAsync(user, TokenOptions.DefaultEmailProvider, ReactivationTokenPurpose);

            await _emailSender.SendEmailAsync(
                user.Email!,
                "Reactivate your MyShipping account",
                $"Your reactivation code is {code}. It expires in a few minutes. If you did not try to sign in, change your password.");

            _securityEventLogger.LogReactivationCodeSent(user.Id.ToString(), user.Email!);

            // The code itself is never written to the audit table
            await AuditAsync(user.Id, AuditActions.ReactivationCodeSent, user.Email!, "Correct password on a deactivated account");
        }

        public async Task<UserResultDto> ReactivateWithCodeAsync(string email, string code)
        {
            // One generic error for every failure, so the response reveals nothing about the account
            var invalid = new UserResultDto { Success = false, Errors = new[] { "The code is invalid or has expired." } };

            var user = await _userManager.FindByEmailAsync(email);
            if (user == null || !user.IsDeactivated || await _userManager.IsLockedOutAsync(user))
                return invalid;

            var isValid = await _userManager.VerifyUserTokenAsync(
                user, TokenOptions.DefaultEmailProvider, ReactivationTokenPurpose, code?.Trim() ?? string.Empty);

            if (!isValid)
            {
                // Counts toward Identity lockout, which limits guessing of the 6-digit code
                await _userManager.AccessFailedAsync(user);
                await AuditAsync(user.Id, AuditActions.FailedReactivationCode, email, "Wrong or expired code");
                _securityEventLogger.LogReactivationCodeFailed(email, "Wrong or expired code");
                return invalid;
            }

            user.IsDeactivated = false;
            user.DeactivatedAt = null;
            var update = await _userManager.UpdateAsync(user);
            if (!update.Succeeded)
                return new UserResultDto { Success = false, Errors = update.Errors.Select(e => e.Description) };

            await _userManager.ResetAccessFailedCountAsync(user);
            await _userManager.UpdateSecurityStampAsync(user);   // makes the code single-use

            await AuditAsync(user.Id, AuditActions.Reactivated, email, "Self-service reactivation, email code verified");
            _securityEventLogger.LogAccountReactivated(user.Id.ToString(), email, email);

            return new UserResultDto { Success = true };
        }

        // ═══════════════════════════════════════════════════════════════
        // Registration and admin-created accounts
        // ═══════════════════════════════════════════════════════════════

        /// <summary>Public sign-up. The role is always "User": a Role posted by the form is ignored.</summary>

        //public async Task<UserResultDto> RegisterAsync(UserDto registerDto)
        //{
        //    var (result, user) = await CreateAccountAsync(registerDto, RoleNames.User);

        //    if (result.Success && user != null)
        //    {
        //        await AuditAsync(user.Id, AuditActions.Registered, user.Email!, "Self-registration");
        //    }

        //    return result;
        //}

        public async Task<UserResultDto> RegisterAsync(UserDto registerDto, Func<string, string, string> buildConfirmationLink)
        {
            var (result, user) = await CreateAccountAsync(registerDto, RoleNames.User, emailConfirmed: false);
            if (!result.Success || user == null)
                return result;

            await AuditAsync(user.Id, AuditActions.Registered, user.Email!, "Self-registration");

            // The account exists even if the email fails; the user can request another one
            await TrySendConfirmationEmailAsync(user, buildConfirmationLink);
            return result;
        }
        public async Task<IdentityResult> ConfirmEmailAsync(string userId, string token)
        {
            // One generic failure for every reason, so the link cannot be used to probe accounts
            var invalid = IdentityResult.Failed(new IdentityError { Description = "This confirmation link is invalid or has expired." });

            if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(token))
                return invalid;

            var user = await _userManager.FindByIdAsync(userId);
            if (user == null)
                return invalid;

            if (user.EmailConfirmed)
                return IdentityResult.Success;

            var result = await _userManager.ConfirmEmailAsync(user, token);
            if (!result.Succeeded)
            {
                _securityEventLogger.LogEmailConfirmationFailed(user.Id, "Invalid or expired token");
                return invalid;
            }

            _securityEventLogger.LogEmailConfirmed(user.Id, user.Email);
            return IdentityResult.Success;
        }


        public async Task ResendConfirmationAsync(string email, Func<string, string, string> buildConfirmationLink)
        {
            // Always finishes silently: the caller shows the same message whether or not the account exists
            var user = await _userManager.FindByEmailAsync(email);
            if (user == null || user.EmailConfirmed || user.IsDeactivated)
                return;

            await TrySendConfirmationEmailAsync(user, buildConfirmationLink);
        }

        private async Task<bool> TrySendConfirmationEmailAsync(ApplicationUser user, Func<string, string, string> buildConfirmationLink)
        {
            try
            {
                var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);
                var link = WebUtility.HtmlEncode(buildConfirmationLink(user.Id, token));
                var name = WebUtility.HtmlEncode(user.FirstName ?? user.Email ?? "there");

                var body = $@"<p>Hi {name},</p>
                <p>Please confirm your email address to activate your MyShipping account:</p>
                <p><a href='{link}'>Confirm my email</a></p>
                <p>If you did not create this account, you can ignore this email.</p>";

                await _emailSender.SendEmailAsync(user.Email!, "Confirm your email - MyShipping", body);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send confirmation email for user {UserId}", user.Id);
                return false;
            }
        }
        /// <summary>Admin-created account (staff). The admin stays signed in as themselves.</summary>
        public async Task<UserResultDto> CreateUserByAdminAsync(UserDto userDto, string adminEmail)
        {
            if (!AssignableRoles.Contains(userDto.Role))
            {
                return new UserResultDto { Success = false, Errors = new[] { "Role:Please select a valid role." } };
            }

            //var (result, user) = await CreateAccountAsync(userDto, userDto.Role);
            var (result, user) = await CreateAccountAsync(userDto, userDto.Role, emailConfirmed: true);
            if (result.Success && user != null)
            {
                await AuditAsync(user.Id, AuditActions.CreatedByAdmin, adminEmail, $"Account created with role {userDto.Role}");
            }

            return result;
        }
  
        /// <summary>Shared account creation. It never signs anyone in.</summary>
        private async Task<(UserResultDto Result, ApplicationUser? User)> CreateAccountAsync(UserDto dto, string role,bool emailConfirmed)
        {
            var errors = new List<string>();

            if (await _userManager.FindByEmailAsync(dto.Email) != null)
                errors.Add("Email:Email is already in use.");

            if (!string.IsNullOrWhiteSpace(dto.Phone) && await _userManager.Users.AnyAsync(u => u.Phone == dto.Phone))
                errors.Add("Phone:Phone number is already in use.");

            if (dto.Password != dto.ConfirmPassword)
                errors.Add("ConfirmPassword:Password and confirmation password do not match");

            if (errors.Any())
            {
                _securityEventLogger.LogRegistrationFailed(dto.Email, string.Join("; ", errors));
                return (new UserResultDto { Success = false, Errors = errors }, null);
            }
            var user = new ApplicationUser
            {
                UserName = dto.Email,
                Email = dto.Email,
                FirstName = dto.FirstName,
                LastName = dto.LastName,
                Phone = dto.Phone,
                NotifyByEmail = dto.NotifyByEmail,
                NotifyBySms = dto.NotifyBySms,
                NotifyShipmentStatusUpdates = dto.NotifyShipmentStatusUpdates,
                NotifyMarketing = dto.NotifyMarketing,
                EmailConfirmed = emailConfirmed      
            };
           

            // The password policy lives in Identity options, so its errors are the single source of truth
            var createResult = await _userManager.CreateAsync(user, dto.Password);
            if (!createResult.Succeeded)
            {
                _securityEventLogger.LogRegistrationFailed(dto.Email,
                    $"User creation failed: {string.Join("; ", createResult.Errors.Select(e => e.Description))}");

                var identityErrors = createResult.Errors.Select(e =>
                    e.Code.Contains("Password", StringComparison.OrdinalIgnoreCase)
                        ? $"Password:{e.Description}"
                        : $"Email:{e.Description}");

                return (new UserResultDto { Success = false, Errors = identityErrors.ToList() }, null);
            }

            var roleResult = await _userManager.AddToRoleAsync(user, role);
            if (!roleResult.Succeeded)
            {
                // Do not leave a half-created account without a role behind
                await _userManager.DeleteAsync(user);

                _securityEventLogger.LogRegistrationFailed(dto.Email,
                    $"Role assignment failed: {string.Join("; ", roleResult.Errors.Select(e => e.Description))}");

                return (new UserResultDto
                {
                    Success = false,
                    Errors = roleResult.Errors.Select(e => $"Role:{e.Description}").ToList()
                }, null);
            }

            _securityEventLogger.LogRegistrationSuccess(user.Id, dto.Email);
            return (new UserResultDto { Success = true }, user);
        }

        // ═══════════════════════════════════════════════════════════════
        // Current user
        // ═══════════════════════════════════════════════════════════════

        // TEMPORARY: IUserService still declares these two methods. The real implementation is
        // UI.Services.CurrentUserService (ICurrentUser). Delete both together with IUserService.
        public Guid GetLoggedInUser()
        {
            var claim = _httpContextAccessor.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier);

            if (!Guid.TryParse(claim, out var userId))
                throw new InvalidOperationException("User ID not found in claims. User might not be authenticated.");

            return userId;
        }

        public Task<Guid> GetLoggedInUserAsync() => Task.FromResult(GetLoggedInUser());

        // ═══════════════════════════════════════════════════════════════
        // User lookup
        // ═══════════════════════════════════════════════════════════════

        public async Task<UserDto> GetUserByIdAsync(string userid)
        {
            var user = await _userManager.FindByIdAsync(userid);
            return await MapUserToUserDtoAsync(user);
        }

        public async Task<UserDto> GetUserByEmailAsync(string email)
        {
            var user = await _userManager.FindByEmailAsync(email);
            return await MapUserToUserDtoAsync(user);
        }

        public async Task<UserDto?> GetCurrentUserByIdentityNameAsync(string? identityName)
        {
            if (string.IsNullOrWhiteSpace(identityName))
            {
                return null;
            }

            return await GetUserByEmailAsync(identityName);
        }

        public async Task<IEnumerable<UserDto>> GetAllUsersAsync()
        {
            var users = await _userManager.Users.ToListAsync();
            var userDtos = new List<UserDto>();

            foreach (var user in users)
            {
                var userDto = await MapUserToUserDtoAsync(user);
                if (userDto != null)
                {
                    userDto.IsLockedOut = await _userManager.IsLockedOutAsync(user);
                    userDtos.Add(userDto);
                }
            }

            return userDtos;
        }

        public async Task<ApplicationUser> FindByEmailAsync(string email)
        {
            return await _userManager.FindByEmailAsync(email);
        }

        public async Task<bool> IsAccountUsableAsync(string userId)
        {
            var user = await _userManager.FindByIdAsync(userId);
            return user != null && !user.IsDeactivated && !await _userManager.IsLockedOutAsync(user);
        }

     
        /// <summary>Paged, searchable users list. The database does the filtering and the paging.</summary>
        public async Task<PagedResult<UserListItemDto>> GetUsersPagedAsync(string? search, int page, int pageSize)
        {
            pageSize = Math.Clamp(pageSize, 5, 100);

            var query = _userManager.Users.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(u =>
                    (u.Email != null && u.Email.Contains(term)) ||
                    (u.FirstName != null && u.FirstName.Contains(term)) ||
                    (u.LastName != null && u.LastName.Contains(term)) ||
                    (u.Phone != null && u.Phone.Contains(term)));
            }

            var totalCount = await query.CountAsync();
            var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
            page = Math.Clamp(page, 1, totalPages);

            var users = await query
                .OrderBy(u => u.FirstName).ThenBy(u => u.LastName).ThenBy(u => u.Email)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            var now = DateTimeOffset.UtcNow;
            var items = new List<UserListItemDto>(users.Count);
            foreach (var u in users)
            {
                // Roles are loaded only for the users on this page, not for all users
                var roles = await _userManager.GetRolesAsync(u);

                items.Add(new UserListItemDto
                {
                    Id = u.Id,
                    FirstName = u.FirstName ?? string.Empty,
                    LastName = u.LastName ?? string.Empty,
                    Email = u.Email ?? string.Empty,
                    Phone = u.Phone ?? string.Empty,
                    Role = roles.FirstOrDefault() ?? string.Empty,
                    IsLockedOut = u.LockoutEnabled && u.LockoutEnd.HasValue && u.LockoutEnd.Value > now,
                    IsDeactivated = u.IsDeactivated
                });
            }

            return new PagedResult<UserListItemDto>
            {
                Items = items,
                Page = page,
                PageNumber = page,
                PageSize = pageSize,
                TotalCount = totalCount
            };
        }

        // ═══════════════════════════════════════════════════════════════
        // Password
        // ═══════════════════════════════════════════════════════════════

        public async Task<string> GeneratePasswordResetTokenAsync(ApplicationUser user)
        {
            return await _userManager.GeneratePasswordResetTokenAsync(user);
        }

        /// <summary>
        /// Resets a password with a valid reset token. Returns a generic failure when the email is
        /// unknown, so the response does not reveal whether the account exists.
        /// </summary>
        public async Task<IdentityResult> ResetPasswordAsync(string email, string token, string newPassword)
        {
            var user = await _userManager.FindByEmailAsync(email);
            if (user == null)
            {
                return IdentityResult.Failed(new IdentityError { Description = "Unable to reset password." });
            }

            return await _userManager.ResetPasswordAsync(user, token, newPassword);
        }

        /// <summary>
        /// Changes the password of a logged-in user who knows the current password
        /// (ResetPasswordAsync is for forgotten passwords and uses an emailed token).
        /// Success and failure go to the security log and to the account audit trail.
        /// </summary>
        public async Task<IdentityResult> ChangePasswordAsync(string email, string currentPassword, string newPassword)
        {
            if (string.IsNullOrWhiteSpace(email))
            {
                _securityEventLogger.LogPasswordChangeFailed("Unknown", "Email cannot be empty");
                return IdentityResult.Failed(new IdentityError { Description = "Unable to change password." });
            }

            var user = await _userManager.FindByEmailAsync(email);
            if (user == null)
            {
                _securityEventLogger.LogPasswordChangeFailed(email, "User not found");

                // Generic message: does not reveal whether the account exists
                return IdentityResult.Failed(new IdentityError { Description = "Unable to change password." });
            }

            var result = await _userManager.ChangePasswordAsync(user, currentPassword, newPassword);

            if (result.Succeeded)
            {
                _securityEventLogger.LogPasswordChangeSuccess(user.Id.ToString(), email);
                await AuditAsync(user.Id, AuditActions.PasswordChanged, email, "User changed their password");
            }
            else
            {
                var failureReason = string.Join("; ", result.Errors.Select(e => e.Description));
                _securityEventLogger.LogPasswordChangeFailed(email, $"Password change failed: {failureReason}");
                await AuditAsync(user.Id, AuditActions.PasswordChangeFailed, email, failureReason);
            }

            return result;
        }

        // ═══════════════════════════════════════════════════════════════
        // Profile
        // ═══════════════════════════════════════════════════════════════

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
                var phoneInUse = await _userManager.Users.AnyAsync(u => u.Phone == userDto.Phone && u.Id != userId);
                if (phoneInUse)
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
            user.UserName = userDto.Email; // Keep username in sync with email
            user.NotifyByEmail = userDto.NotifyByEmail;
            user.NotifyBySms = userDto.NotifyBySms;
            user.NotifyShipmentStatusUpdates = userDto.NotifyShipmentStatusUpdates;
            user.NotifyMarketing = userDto.NotifyMarketing;
            user.DefaultCountryId = userDto.DefaultCountryId;
            user.DefaultCityId = userDto.DefaultCityId;
            user.DefaultCarrierId = userDto.DefaultCarrierId;
            user.DefaultShippingPackageId = userDto.DefaultShippingPackageId;
            user.DefaultShippingTypeId = userDto.DefaultShippingTypeId;
            user.IsDeactivated = userDto.IsDeactivated;
            user.DeactivatedAt = userDto.DeactivatedAt;

            var result = await _userManager.UpdateAsync(user);

            return result.Succeeded
                ? new UserResultDto { Success = true }
                : new UserResultDto { Success = false, Errors = result.Errors.Select(e => e.Description) };
        }

        // ═══════════════════════════════════════════════════════════════
        // Admin: lock, unlock, role
        // ═══════════════════════════════════════════════════════════════

        public async Task<IdentityResult> LockUserAsync(string userId, string adminEmail, string? reason = null)
        {
            var user = await _userManager.FindByIdAsync(userId);
            if (user == null)
            {
                return IdentityResult.Failed(new IdentityError { Description = "User not found." });
            }

            // Guard 1: an admin cannot lock their own account
            if (IsCurrentUser(user))
            {
                return IdentityResult.Failed(new IdentityError { Description = "You cannot lock your own account." });
            }

            // Guard 2: never lock the last admin who can still log in
            if (await _userManager.IsInRoleAsync(user, RoleNames.Admin) && !await HasAnotherUsableAdminAsync(user))
            {
                return IdentityResult.Failed(new IdentityError { Description = "You cannot lock the last active administrator." });
            }

            // Lockout must be enabled first, otherwise SetLockoutEndDateAsync refuses to set the end date
            var enableResult = await _userManager.SetLockoutEnabledAsync(user, true);
            if (!enableResult.Succeeded) return enableResult;

            // 100 years is effectively permanent; LoginAsync treats anything over 1 hour as an admin lock
            var result = await _userManager.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddYears(100));
            if (!result.Succeeded) return result;

            // Invalidates the user's open sessions (the cookie is re-checked by SecurityStampValidator)
            await RefreshSecurityStampAsync(user);

            await AuditAsync(userId, AuditActions.LockedByAdmin, adminEmail, reason ?? "Admin locked the account");

            return result;
        }

        public async Task<IdentityResult> UnlockUserAsync(string userId, string adminEmail, string? reason = null)
        {
            var user = await _userManager.FindByIdAsync(userId);
            if (user == null)
            {
                return IdentityResult.Failed(new IdentityError { Description = "User not found." });
            }

            var result = await _userManager.SetLockoutEndDateAsync(user, null);
            if (!result.Succeeded)
            {
                return result;
            }

            // Clear the failed-attempt counter, otherwise the next wrong password can lock the user again immediately
            await _userManager.ResetAccessFailedCountAsync(user);

            await AuditAsync(userId, AuditActions.UnlockedByAdmin, adminEmail, reason ?? "Admin unlocked the account");

            return result;
        }

        /// <summary>
        /// Old two-argument version, kept only because IUserService still declares it.
        /// It now goes through the guarded and audited method, so it can no longer be used to
        /// bypass the "last admin" rule. Delete it together with IUserService.
        /// </summary>
        public Task<IdentityResult> ChangeUserRoleAsync(string userId, string newRole)
        {
            var actor = _httpContextAccessor.HttpContext?.User?.Identity?.Name ?? "unknown";
            return ChangeUserRoleAsync(userId, newRole, actor);
        }

        /// <summary>Changes a user's role with guards (valid role, not your own admin role, not the last admin) and an audit row.</summary>
        public async Task<IdentityResult> ChangeUserRoleAsync(string userId, string newRole, string adminEmail)
        {
            if (!AssignableRoles.Contains(newRole))
                return IdentityResult.Failed(new IdentityError { Description = "Invalid role." });

            var user = await _userManager.FindByIdAsync(userId);
            if (user == null)
                return IdentityResult.Failed(new IdentityError { Description = "User not found." });

            var currentRoles = (await _userManager.GetRolesAsync(user)).ToList();
            if (currentRoles.Count == 1 && currentRoles[0] == newRole)
                return IdentityResult.Success;   // nothing changed, nothing to audit

            // Taking the Admin role away: not from yourself, and never from the last usable admin
            if (currentRoles.Contains(RoleNames.Admin) && newRole != RoleNames.Admin)
            {
                if (IsCurrentUser(user))
                    return IdentityResult.Failed(new IdentityError { Description = "You cannot remove your own administrator role." });

                if (!await HasAnotherUsableAdminAsync(user))
                    return IdentityResult.Failed(new IdentityError { Description = "You cannot remove the role of the last active administrator." });
            }

            if (currentRoles.Any())
            {
                var removeResult = await _userManager.RemoveFromRolesAsync(user, currentRoles);
                if (!removeResult.Succeeded) return removeResult;
            }

            var addResult = await _userManager.AddToRoleAsync(user, newRole);
            if (!addResult.Succeeded)
            {
                // Put the old roles back so the user is never left without a role
                if (currentRoles.Any()) await _userManager.AddToRolesAsync(user, currentRoles);
                return addResult;
            }

            // Invalidate sessions that were issued with the old role claim
            await RefreshSecurityStampAsync(user);

            await AuditAsync(user.Id, AuditActions.RoleChanged, adminEmail, $"{(currentRoles.FirstOrDefault() ?? "none")} -> {newRole}");

            return IdentityResult.Success;
        }

        private async Task<bool> HasAnotherUsableAdminAsync(ApplicationUser user)
        {
            var now = DateTimeOffset.UtcNow;
            var admins = await _userManager.GetUsersInRoleAsync(RoleNames.Admin);
            return admins.Any(a =>
                a.Id != user.Id &&
                !a.IsDeactivated &&
                !(a.LockoutEnd.HasValue && a.LockoutEnd.Value > now));
        }

        // ═══════════════════════════════════════════════════════════════
        // Sessions
        // ═══════════════════════════════════════════════════════════════

        /// <summary>
        /// Signs out all other devices of the current user by changing the security stamp
        /// (other cookies fail validation), then refreshes the current session so it stays signed in.
        /// </summary>
        public async Task<AccountOperationResultDto> SignOutOtherDevicesAsync(string email)
        {
            if (string.IsNullOrWhiteSpace(email))
            {
                return new AccountOperationResultDto { Success = false, RequiresLogin = true };
            }

            var appUser = await _userManager.FindByEmailAsync(email);
            if (appUser == null)
            {
                return new AccountOperationResultDto { Success = false, RequiresLogin = true };
            }

            try
            {
                var updateResult = await _userManager.UpdateSecurityStampAsync(appUser);
                if (!updateResult.Succeeded)
                {
                    _logger.LogError("Failed to update security stamp for user {Email}. Errors: {Errors}",
                        email, string.Join(", ", updateResult.Errors.Select(e => e.Description)));

                    return new AccountOperationResultDto
                    {
                        Success = false,
                        Errors = updateResult.Errors.Select(e => e.Description)
                    };
                }

                await _signInManager.RefreshSignInAsync(appUser);

                _logger.LogInformation("Security stamp updated for user {Email}. Other sessions signed out.", email);

                return new AccountOperationResultDto { Success = true };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating security stamp for user {Email}", email);
                return new AccountOperationResultDto
                {
                    Success = false,
                    Errors = new[] { ex.Message }
                };
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // Deactivation
        // ═══════════════════════════════════════════════════════════════

        /// <summary>
        /// User-initiated deactivation of their own account. The user can get the account back
        /// with the emailed reactivation code, or an admin can reactivate it.
        /// </summary>
        public async Task<AccountOperationResultDto> DeactivateCurrentUserAccountAsync(string? identityName)
        {
            if (string.IsNullOrWhiteSpace(identityName))
            {
                return new AccountOperationResultDto { Success = false, RequiresLogin = true };
            }

            var appUser = await _userManager.FindByEmailAsync(identityName);
            if (appUser == null)
            {
                return new AccountOperationResultDto { Success = false, RequiresLogin = true };
            }

            try
            {
                if (appUser.IsDeactivated)
                {
                    _logger.LogWarning("User {Email} attempted to deactivate an already-deactivated account", identityName);
                    return new AccountOperationResultDto
                    {
                        Success = false,
                        Errors = new[] { "This account is already deactivated." }
                    };
                }

                appUser.IsDeactivated = true;
                appUser.DeactivatedAt = DateTime.UtcNow;

                var result = await _userManager.UpdateAsync(appUser);
                if (!result.Succeeded)
                {
                    _logger.LogError("Failed to deactivate user {Email}. Errors: {Errors}",
                        identityName, string.Join(", ", result.Errors.Select(e => e.Description)));

                    return new AccountOperationResultDto
                    {
                        Success = false,
                        Errors = result.Errors.Select(e => e.Description)
                    };
                }

                await RefreshSecurityStampAsync(appUser);

                await AuditAsync(appUser.Id, AuditActions.Deactivated, identityName, "User-initiated account deactivation");

                // Sign out the current session after deactivation
                await LogoutAsync();

                _logger.LogInformation("User {Email} deactivated their account at {Time}", identityName, appUser.DeactivatedAt);

                return new AccountOperationResultDto { Success = true };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deactivating user {Email}", identityName);
                return new AccountOperationResultDto
                {
                    Success = false,
                    Errors = new[] { "An unexpected error occurred. Please try again later." }
                };
            }
        }

        /// <summary>Admin reactivation of a deactivated account, with an audit row.</summary>
        public async Task<IdentityResult> ReactivateUserAsync(string userId, string adminEmail, string? reason = null)
        {
            var user = await _userManager.FindByIdAsync(userId);
            if (user == null)
            {
                return IdentityResult.Failed(new IdentityError { Description = "User not found." });
            }

            if (!user.IsDeactivated)
            {
                return IdentityResult.Failed(new IdentityError { Description = "User account is not deactivated." });
            }

            try
            {
                user.IsDeactivated = false;
                user.DeactivatedAt = null;

                var result = await _userManager.UpdateAsync(user);
                if (!result.Succeeded)
                {
                    _logger.LogError("Failed to reactivate user {UserId}. Errors: {Errors}",
                        userId, string.Join(", ", result.Errors.Select(e => e.Description)));
                    return result;
                }

                await AuditAsync(user.Id, AuditActions.Reactivated, adminEmail, reason ?? "Admin-initiated account reactivation");

                _logger.LogInformation("Admin {Admin} reactivated user {UserId} at {Time}", adminEmail, userId, DateTime.UtcNow);

                return IdentityResult.Success;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reactivating user {UserId}", userId);
                return IdentityResult.Failed(new IdentityError { Description = ex.Message });
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // Personal data export
        // ═══════════════════════════════════════════════════════════════

        public async Task<PersonalDataExportDto> BuildPersonalDataExportAsync(string? identityName)
        {
            var user = await GetCurrentUserByIdentityNameAsync(identityName);
            if (user == null)
            {
                return new PersonalDataExportDto
                {
                    Success = false,
                    RequiresLogin = string.IsNullOrWhiteSpace(identityName)
                };
            }

            var auditLogs = await _auditService.GetUserAuditLogsAsync(user.Id.ToString(), limit: 100);

            var payload = new
            {
                user.Id,
                user.Email,
                user.FirstName,
                user.LastName,
                user.Phone,

                NotificationPreferences = new
                {
                    user.NotifyByEmail,
                    user.NotifyBySms,
                    user.NotifyShipmentStatusUpdates,
                    user.NotifyMarketing
                },

                ShippingDefaults = new
                {
                    user.DefaultCountryId,
                    user.DefaultCityId,
                    user.DefaultCarrierId,
                    user.DefaultShippingPackageId,
                    user.DefaultShippingTypeId
                },

                AccountStatus = new
                {
                    user.IsDeactivated,
                    user.DeactivatedAt
                },

                AuditLogs = auditLogs.Select(a => new
                {
                    a.Action,
                    a.Reason,
                    a.InitiatedBy,
                    a.IpAddress,
                    a.Timestamp
                }).ToList(),

                ExportedAtUtc = DateTime.UtcNow
            };

            var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });

            return new PersonalDataExportDto
            {
                Success = true,
                Content = Encoding.UTF8.GetBytes(json),
                FileName = $"myshipping-personal-data-{DateTime.UtcNow:yyyyMMddHHmmss}.json"
            };
        }

        // ═══════════════════════════════════════════════════════════════
        // Helpers
        // ═══════════════════════════════════════════════════════════════

        /// <summary>Writes one row to the account audit trail, with the client IP of the current request.</summary>
        private Task AuditAsync(string userId, string action, string initiatedBy, string? reason = null)
        {
            return _auditService.LogAccountActionAsync(
                userId: userId,
                action: action,
                initiatedBy: initiatedBy,
                reason: reason,
                ipAddress: GetClientIpAddress());
        }

        /// <summary>
        /// Changes the security stamp, which invalidates open login cookies.
        /// The result is checked here, so a failure is logged instead of silently ignored.
        /// </summary>
        private async Task RefreshSecurityStampAsync(ApplicationUser user)
        {
            var stampResult = await _userManager.UpdateSecurityStampAsync(user);
            if (!stampResult.Succeeded)
            {
                _logger.LogError("Failed to refresh security stamp for {UserId}: {Errors}",
                    user.Id, string.Join(", ", stampResult.Errors.Select(e => e.Description)));
            }
        }

        private bool IsCurrentUser(ApplicationUser user)
        {
            var currentUserId = _httpContextAccessor.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier);
            return string.Equals(currentUserId, user.Id, StringComparison.OrdinalIgnoreCase);
        }

        private string? GetClientIpAddress()
        {
            return _httpContextAccessor.HttpContext?.Connection?.RemoteIpAddress?.ToString();
        }

        private async Task<UserDto> MapUserToUserDtoAsync(ApplicationUser user)
        {
            if (user == null) return null;

            var roles = await _userManager.GetRolesAsync(user);

            return new UserDto
            {
                Id = Guid.Parse(user.Id),
                Email = user.Email ?? string.Empty,
                FirstName = user.FirstName ?? string.Empty,
                LastName = user.LastName ?? string.Empty,
                Phone = user.Phone ?? string.Empty,
                Role = roles.FirstOrDefault() ?? "User",
                NotifyByEmail = user.NotifyByEmail,
                NotifyBySms = user.NotifyBySms,
                NotifyShipmentStatusUpdates = user.NotifyShipmentStatusUpdates,
                NotifyMarketing = user.NotifyMarketing,
                DefaultCountryId = user.DefaultCountryId,
                DefaultCityId = user.DefaultCityId,
                DefaultCarrierId = user.DefaultCarrierId,
                DefaultShippingPackageId = user.DefaultShippingPackageId,
                DefaultShippingTypeId = user.DefaultShippingTypeId,
                IsDeactivated = user.IsDeactivated,
                DeactivatedAt = user.DeactivatedAt
            };
        }
    }
}


























