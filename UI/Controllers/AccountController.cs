

using Business.Contracts;
using Business.Contracts.Logging;
using Business.DTOS;
using Business.Services;
using Business.Services.Logging;
using DataAccessLayer.UserModels;
using Domains;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;
using UI.Helpers;
using UI.Models;
using UI.Services;

namespace UI.Controllers
{
    public class AccountController : Controller
    {
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly IUIUserService _userService;
        private readonly GenericApiClient _genericApiClient;
        private readonly IEmailSender _emailSender;
        private readonly ILogger<AccountController> _logger;
        private readonly ISecurityEventLogger _securityEventLogger;
        private readonly AccountHelper _accountHelper;
        private readonly IRefreshToken _refreshTokenService;

        public AccountController(
            IUIUserService userService,
            SignInManager<ApplicationUser> signInManager,
            GenericApiClient genericApiClient,
            IEmailSender emailSender,
            ILogger<AccountController> logger,
            ISecurityEventLogger securityEventLogger,
            AccountHelper accountHelper, IRefreshToken refreshTokenService)
        {
            _signInManager = signInManager;
            _userService = userService;
            _genericApiClient = genericApiClient;
            _emailSender = emailSender;
            _logger = logger;
            _securityEventLogger = securityEventLogger;
            _accountHelper = accountHelper;
            _refreshTokenService = refreshTokenService;
        }

        // ═══════════════════════════════════════════════════════════════
        // Access token for the browser's API calls
        // ═══════════════════════════════════════════════════════════════

        /// <summary>
        /// Returns the JWT access token stored in the login cookie's claims.
        /// Called by client-side JavaScript (ApiClient.js) to obtain the token for WebApi calls.
        /// </summary>
        [HttpGet]
        [Authorize]
        public async Task<IActionResult> GetAccessToken()
        {
            var token = User.FindFirst("AccessToken")?.Value;

            if (string.IsNullOrEmpty(token))
            {
                await _securityEventLogger.LogFailedLogin(
                    User.Identity?.Name ?? "Unknown",
                    "AccessToken claim missing");

                return Unauthorized(new { message = "Token not found in claims" });
            }

            _logger.LogInformation("GetAccessToken returning token for {User}", User.Identity?.Name);

            return Ok(new { token });
        }

        // ═══════════════════════════════════════════════════════════════
        // Login / logout
        // ═══════════════════════════════════════════════════════════════

        [HttpGet]
        [AllowAnonymous]
        public IActionResult Login()
        {
            return View();
        }

        /// <summary>
        /// Hybrid login:
        /// 1. Validates the credentials with Identity (password, lockout, deactivated state).
        /// 2. Gets a JWT access token and a refresh token from the Web API.
        /// 3. Signs the user in with the Identity cookie, carrying the access token as a claim.
        /// SignInAsync completes BEFORE the redirect, so the first page already has the token.
        /// </summary>
        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("login")]
        public async Task<IActionResult> Login(LoginDto model, string? returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;

            if (!ModelState.IsValid)
            {
                _logger.LogWarning("Login attempt with invalid ModelState: {ValidationErrors}",
                    string.Join(", ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage)));
                return View(model);
            }

            try
            {
                var result = await _userService.LoginAsync(model);
                if (!result.Success)
                {
                    if (result.ReactivationCodeSent)
                    {
                        TempData["ReactivateEmail"] = model.Email;
                        return RedirectToAction(nameof(ReactivateAccount));
                    }

                    _accountHelper.AddErrorsToModelState(ModelState, result.Errors);
                    return View(model);
                }

                if (result.EmailNotConfirmed)
                {
                    ViewBag.ShowResendLink = true;
                }

                var loginResponse = await _genericApiClient.PostAsync<LoginResponse>("api/auth/login", model);
                if (loginResponse == null
                    || string.IsNullOrEmpty(loginResponse.AccessToken)
                    || string.IsNullOrEmpty(loginResponse.RefreshToken))
                {
                    await _securityEventLogger.LogFailedLogin(model.Email, "API returned an incomplete response");
                    ModelState.AddModelError(string.Empty,
                        ResourceTextHelper.L("LoginErrorMessage", "An error occurred during login. Please try again."));
                    return View(model);
                }

                // Refresh token in an HttpOnly cookie (JavaScript cannot read it)
                Response.Cookies.Append("RefreshToken", loginResponse.RefreshToken, new CookieOptions
                {
                    HttpOnly = true,
                    Secure = true,
                    SameSite = SameSiteMode.None,
                    Expires = DateTime.UtcNow.AddDays(7)
                });

                // The principal is built by Identity, so it carries the security stamp claim;
                // the access token is added as one extra claim.
                var dbUser = await _userService.GetUserByEmailAsync(model.Email);
                var principal = await _userService.CreateLoginPrincipalAsync(model.Email, loginResponse.AccessToken);

                await HttpContext.SignInAsync(
                    IdentityConstants.ApplicationScheme,
                    principal,
                    new AuthenticationProperties
                    {
                        IsPersistent = model.RememberMe,
                        ExpiresUtc = model.RememberMe
                            ? DateTimeOffset.UtcNow.AddDays(1)
                            : DateTimeOffset.UtcNow.AddHours(20),
                        AllowRefresh = true,
                        IssuedUtc = DateTimeOffset.UtcNow
                    });

                // A local return URL wins (for example the page the user was on when the session expired).
                // LocalRedirect also protects against open-redirect attacks.
                if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                {
                    _logger.LogInformation("Redirecting user {Email} to return URL: {ReturnUrl}", model.Email, returnUrl);
                    return LocalRedirect(returnUrl);
                }

                return RedirectAfterLogin(dbUser?.Role, model.Email);
            }
            catch (Exception ex)
            {
                await _securityEventLogger.LogFailedLogin(model.Email, $"Exception during login: {ex.Message}");
                ModelState.AddModelError(string.Empty,
                    ResourceTextHelper.L("UnexpectedErrorMessage", "An unexpected error occurred. Please try again later."));
                return View(model);
            }
        }

        private IActionResult RedirectAfterLogin(string? role, string email)
        {
            switch (role?.ToLowerInvariant())
            {
                case "admin":
                    _logger.LogInformation("Redirecting Admin user {Email} to admin dashboard", email);
                    return RedirectToAction("Index", "Home", new { area = "admin" });

                case "reviewer":
                case "operation":
                case "operationmanager":
                    _logger.LogInformation("Redirecting {Role} user {Email} to Shipments List", role, email);
                    return RedirectToAction("List", "Shipments", new { area = "admin" });

                default:
                    _logger.LogInformation("Redirecting user {Email} to home page", email);
                    return RedirectToAction("Index", "Home");
            }
        }

        /// <summary>GET: shows the logout confirmation view.</summary>
        [HttpGet]
        public IActionResult Logout()
        {
            return View();
        }

        /// <summary>POST: signs the user out. Protected against CSRF with an anti-forgery token.</summary>
        /// 
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize]
        public async Task<IActionResult> LogoutConfirmed()
        {
            var userId = User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            // Cancel the refresh token on the server. Deleting the cookie alone is not enough,
            // because anyone who copied the cookie could still use it.
            if (!string.IsNullOrEmpty(userId))
            {
                try
                {
                    await _refreshTokenService.RevokeAllUserTokensAsync(userId, "User logout");
                }
                catch (Exception ex)
                {
                    // Logging out of the website must still work if this fails
                    _logger.LogError(ex, "Could not revoke refresh tokens during logout for user {UserId}", userId);
                }
            }

            // Remove the browser's copy. The options must match the ones used when the cookie was created.
            Response.Cookies.Delete("RefreshToken", new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.None
            });

            await _userService.LogoutAsync();

            // Logged here because this controller is the only place that handles logout
            _securityEventLogger.LogLogout(userId);

            return RedirectToAction("Index", "Home");
        }
        //[HttpPost]
        //[ValidateAntiForgeryToken]
        //[Authorize]
        //public async Task<IActionResult> LogoutConfirmed()
        //{
        //    var userId = User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        //    await _userService.LogoutAsync();

        //    // Logged here because this controller is the only place that handles logout
        //    _securityEventLogger.LogLogout(userId);

        //    return RedirectToAction("Index", "Home");
        //}

        // ═══════════════════════════════════════════════════════════════
        // Register
        // ═══════════════════════════════════════════════════════════════

        [HttpGet]
        [AllowAnonymous]
        public IActionResult Register()
        {
            return View();
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("login")]
        public async Task<IActionResult> Register(UserDto user)
        {
            TempData["MessageType"] = null;

            if (!ModelState.IsValid)
            {
                _logger.LogWarning("Register attempt with invalid ModelState: {Errors}",
                    string.Join(", ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage)));
                return View(user);
            }

            try
            {

                var result = await _userService.RegisterAsync(user, BuildConfirmationLink);

                if (result.Success)
                {
                    TempData["MessageType"] = MessageType.RegistrationSuccess;
                    TempData["SuccessMessage"] = ResourceTextHelper.L(
                        "RegistrationConfirmEmailMessage",
                        "Registration successful! Please check your email and confirm your address before logging in.");
                    return RedirectToAction(nameof(Login));
                }

                _accountHelper.AddErrorsToModelState(ModelState, result.Errors);
                TempData["MessageType"] = MessageType.RegistrationFailed;
                return View(user);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during registration");
                ModelState.AddModelError(string.Empty,
                    ResourceTextHelper.L("UnexpectedErrorMessage", "An unexpected error occurred. Please try again later."));
                TempData["MessageType"] = MessageType.RegistrationFailed;
                return View(user);
            }
        }

        private string BuildConfirmationLink(string userId, string token) =>
            Url.Action(nameof(ConfirmEmail), "Account", new { userId, token }, Request.Scheme)!;

        [HttpGet]
        [AllowAnonymous]
        [EnableRateLimiting("login")]
        public async Task<IActionResult> ConfirmEmail(string userId, string token)
        {
            var result = await _userService.ConfirmEmailAsync(userId, token);
            ViewBag.Succeeded = result.Succeeded;
            return View();
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ResendConfirmation(string? email)
        {
            ViewBag.Email = email;
            return View();
        }
        [HttpPost]
        [ActionName("ResendConfirmation")]   // URL and asp-action stay "ResendConfirmation"
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("login")]
        public async Task<IActionResult> ResendConfirmationPost(string email)
        {
            if (!string.IsNullOrWhiteSpace(email))
            {
                try { await _userService.ResendConfirmationAsync(email.Trim(), BuildConfirmationLink); }
                catch (Exception ex) { _logger.LogError(ex, "Resend confirmation failed"); }
            }

            TempData["SuccessMessage"] = "If an unconfirmed account exists for that address, a new confirmation email has been sent.";
            return RedirectToAction(nameof(ResendConfirmation));
            
        }

       

        [HttpGet]
        [AllowAnonymous]
        public IActionResult AccessDenied()
        {
            _logger.LogWarning("Access denied for user {User} to path {Path}",
                User?.Identity?.Name ?? "Anonymous",
                Request.Headers["Referer"].ToString());

            return View();
        }

        // ═══════════════════════════════════════════════════════════════
        // Settings
        // ═══════════════════════════════════════════════════════════════

        [HttpGet]
        [Authorize]
        public async Task<IActionResult> Settings()
        {
            try
            {
                var userEmail = User?.Identity?.Name;
                if (string.IsNullOrWhiteSpace(userEmail))
                {
                    return RedirectToAction(nameof(Login));
                }

                var user = await _userService.GetCurrentUserByIdentityNameAsync(userEmail);
                if (user == null)
                {
                    TempData["MessageType"] = MessageType.UpdateFailed;
                    return RedirectToAction("Index", "Home");
                }

                var pageModel = _accountHelper.CreateSettingsPageModelFromUser(user);
                await _accountHelper.PopulateShippingPreferenceOptionsAsync(pageModel.ShippingPreferences);

                return View(pageModel);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading account settings for {User}", User?.Identity?.Name);
                TempData["MessageType"] = MessageType.UpdateFailed;
                return RedirectToAction("Index", "Home");
            }
        }

        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Settings([Bind(Prefix = "Profile")] AccountSettingsViewModel model)
        {
            if (!ModelState.IsValid)
            {
                var userOnInvalid = await LoadCurrentUserForSettingsAsync();
                return View(await BuildSettingsPageAsync(model, userOnInvalid));
            }

            try
            {
                var userEmail = User?.Identity?.Name;
                if (string.IsNullOrWhiteSpace(userEmail))
                {
                    return RedirectToAction(nameof(Login));
                }

                var user = await _userService.GetUserByEmailAsync(userEmail);
                if (user == null)
                {
                    SetUpdateFailed("SaveFailedMessage", "Unable to update account settings.");
                    return RedirectToAction("Index", "Home");
                }

                var previousPhone = user.Phone ?? string.Empty;
                var previousFirstName = user.FirstName ?? string.Empty;
                var previousLastName = user.LastName ?? string.Empty;

                user.FirstName = model.FirstName;
                user.LastName = model.LastName;
                user.Phone = model.Phone;

                var updateResult = await _userService.UpdateUserAsync(user.Id.ToString(), user);
                if (!updateResult.Success)
                {
                    _accountHelper.AddErrorsToModelState(ModelState, updateResult.Errors);
                    SetUpdateFailed("SaveFailedMessage", "Unable to update account settings.");
                    return View(await BuildSettingsPageAsync(model, user));
                }

                var culture = (model.Language == "ar") ? "ar" : "en";

                var isPhoneChanged = !string.Equals(previousPhone, model.Phone, StringComparison.Ordinal);
                var isNameChanged =
                    !string.Equals(previousFirstName, model.FirstName, StringComparison.Ordinal) ||
                    !string.Equals(previousLastName, model.LastName, StringComparison.Ordinal);

                TempData["MessageType"] = MessageType.UpdateSuccess;
                TempData["UpdateSuccessTitle"] = ResourceTextHelper.L("UpdateSuccessTitle", "Updated Successfully.");

                if (isPhoneChanged && isNameChanged)
                {
                    TempData["UpdateSuccessMessage"] = ResourceTextHelper.L("NameAndPhoneChangedSuccessMessage", "Name and phone number changed successfully.");
                    await NotifyAccountChangeAsync(user.NotifyByEmail, userEmail, "name and phone",
                        () => _emailSender.SendAccountNameAndPhoneChangedNotificationAsync(userEmail, model.FirstName, model.LastName, model.Phone));
                }
                else if (isPhoneChanged)
                {
                    TempData["UpdateSuccessMessage"] = ResourceTextHelper.L("PhoneChangedSuccessMessage", "Phone number changed successfully.");
                    await NotifyAccountChangeAsync(user.NotifyByEmail, userEmail, "phone",
                        () => _emailSender.SendAccountPhoneChangedNotificationAsync(userEmail, model.Phone));
                }
                else if (isNameChanged)
                {
                    TempData["UpdateSuccessMessage"] = ResourceTextHelper.L("NameChangedSuccessMessage", "Name changed successfully.");
                    await NotifyAccountChangeAsync(user.NotifyByEmail, userEmail, "name",
                        () => _emailSender.SendAccountNameChangedNotificationAsync(userEmail, model.FirstName, model.LastName));
                }
                else
                {
                    TempData["UpdateSuccessMessage"] = ResourceTextHelper.L("UpdateSuccessMessage", "Updated Successfully.");
                }

                return RedirectToAction("SetLanguage", "Home", new
                {
                    culture,
                    returnUrl = Url.Action(nameof(Settings), "Account")
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating account settings for {User}", User?.Identity?.Name);
                SetUpdateFailed("SaveFailedMessage", "Unable to update account settings.");

                var userOnException = await LoadCurrentUserForSettingsAsync();
                return View(await BuildSettingsPageAsync(model, userOnException));
            }
        }

        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ChangePassword([Bind(Prefix = "Security")] AccountSecuritySettingsViewModel model)
        {
            if (!ModelState.IsValid)
            {
                SetUpdateFailed("PasswordChangedFailedMessage", "Password change failed.");
                return RedirectToAction(nameof(Settings));
            }

            try
            {
                var userEmail = User?.Identity?.Name;
                if (string.IsNullOrWhiteSpace(userEmail))
                {
                    return RedirectToAction(nameof(Login));
                }

                // UserService.ChangePasswordAsync writes the security log and the audit row
                var result = await _userService.ChangePasswordAsync(userEmail, model.CurrentPassword, model.NewPassword);

                if (!result.Succeeded)
                {
                    SetUpdateFailed("PasswordChangedFailedMessage", "Password change failed.");
                    return RedirectToAction(nameof(Settings));
                }

                TempData["MessageType"] = MessageType.UpdateSuccess;
                TempData["UpdateSuccessTitle"] = ResourceTextHelper.L("UpdateSuccessTitle", "Updated Successfully.");
                TempData["UpdateSuccessMessage"] = ResourceTextHelper.L("PasswordChangedSuccessMessage", "Password changed successfully.");

                await EndOtherSessionsAsync(User.FindFirstValue(ClaimTypes.NameIdentifier));

                try
                {
                    var appUser = await _userService.FindByEmailAsync(userEmail);
                    if (appUser != null)
                    {
                        // Identity changed the security stamp; refresh the current session so it stays signed in
                        await _signInManager.RefreshSignInAsync(appUser);
                    }
                }
                catch (Exception refreshEx)
                {
                    _logger.LogWarning(refreshEx, "Password changed for {User} but session refresh failed.", User?.Identity?.Name);
                }

                // Mandatory security alert: always sent, whatever the user's notification preferences
                try
                {
                    await _emailSender.SendAccountPasswordChangedNotificationAsync(userEmail);
                    _logger.LogInformation("Critical password change notification sent to {Email}", userEmail);
                }
                catch (Exception emailEx)
                {
                    // Do not fail the password change if the email cannot be sent
                    _logger.LogError(emailEx, "Failed to send password change notification to {Email}", userEmail);
                }

                return RedirectToAction(nameof(Settings));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during password change for {User}", User?.Identity?.Name);
                SetUpdateFailed("PasswordChangedFailedMessage", "Password change failed.");
                return RedirectToAction(nameof(Settings));
            }
        }

        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateNotifications([Bind(Prefix = "Notifications")] AccountNotificationSettingsViewModel model)
        {
            const string failedKey = "NotificationPreferencesChangedFailedMessage";
            const string failedText = "Notification preferences update failed.";

            try
            {
                var userEmail = User?.Identity?.Name;
                if (string.IsNullOrWhiteSpace(userEmail))
                {
                    return RedirectToAction(nameof(Login));
                }

                var user = await _userService.GetUserByEmailAsync(userEmail);
                if (user == null)
                {
                    SetUpdateFailed(failedKey, failedText);
                    return RedirectToAction("Index", "Home");
                }

                user.NotifyByEmail = model.NotifyByEmail;
                user.NotifyBySms = model.NotifyBySms;
                user.NotifyShipmentStatusUpdates = model.NotifyShipmentStatusUpdates;
                user.NotifyMarketing = model.NotifyMarketing;

                var updateResult = await _userService.UpdateUserAsync(user.Id.ToString(), user);
                if (!updateResult.Success)
                {
                    SetUpdateFailed(failedKey, failedText);
                    return RedirectToAction(nameof(Settings));
                }

                SetUpdateSucceeded("NotificationPreferencesChangedSuccessMessage", "Notification preferences changed successfully.");
                return RedirectToAction(nameof(Settings));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating notification preferences for {User}", User?.Identity?.Name);
                SetUpdateFailed(failedKey, failedText);
                return RedirectToAction(nameof(Settings));
            }
        }

        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateShippingPreferences([Bind(Prefix = "ShippingPreferences")] AccountShippingPreferencesViewModel model)
        {
            const string failedKey = "ShippingPreferencesChangedFailedMessage";
            const string failedText = "Shipping preferences update failed.";

            try
            {
                var userEmail = User?.Identity?.Name;
                if (string.IsNullOrWhiteSpace(userEmail))
                {
                    return RedirectToAction(nameof(Login));
                }

                var user = await _userService.GetUserByEmailAsync(userEmail);
                if (user == null)
                {
                    SetUpdateFailed(failedKey, failedText);
                    return RedirectToAction("Index", "Home");
                }

                user.DefaultCountryId = model.DefaultCountryId;
                user.DefaultCityId = model.DefaultCityId;
                user.DefaultCarrierId = model.DefaultCarrierId;
                user.DefaultShippingPackageId = model.DefaultShippingPackageId;
                user.DefaultShippingTypeId = model.DefaultShippingTypeId;

                var updateResult = await _userService.UpdateUserAsync(user.Id.ToString(), user);
                if (!updateResult.Success)
                {
                    SetUpdateFailed(failedKey, failedText);
                    return RedirectToAction(nameof(Settings));
                }

                SetUpdateSucceeded("ShippingPreferencesChangedSuccessMessage", "Shipping preferences changed successfully.");
                return RedirectToAction(nameof(Settings));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating shipping preferences for {User}", User?.Identity?.Name);
                SetUpdateFailed(failedKey, failedText);
                return RedirectToAction(nameof(Settings));
            }
        }

        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DownloadPersonalData()
        {
            try
            {
                var result = await _userService.BuildPersonalDataExportAsync(User?.Identity?.Name);
                if (result.RequiresLogin)
                {
                    return RedirectToAction(nameof(Login));
                }

                if (!result.Success || result.Content == null)
                {
                    TempData["MessageType"] = MessageType.UpdateFailed;
                    return RedirectToAction("Index", "Home");
                }

                return File(result.Content, result.ContentType, result.FileName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error exporting personal data for {User}", User?.Identity?.Name);
                TempData["MessageType"] = MessageType.UpdateFailed;
                return RedirectToAction(nameof(Settings));
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // Deactivate / reactivate / other devices
        // ═══════════════════════════════════════════════════════════════

        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeactivateAccount()
        {
            try
            {
                var userEmail = User?.Identity?.Name;
                if (string.IsNullOrWhiteSpace(userEmail))
                {
                    TempData["MessageType"] = MessageType.UpdateFailed;
                    return RedirectToAction(nameof(Settings));
                }

                var result = await _userService.DeactivateCurrentUserAccountAsync(userEmail);

                if (result.Success)
                {
                    // The service already signed the user out
                    TempData["MessageType"] = MessageType.Deactivated;
                    TempData["Message"] = ResourceTextHelper.L("AccountDeactivatedMessage", "Your account has been deactivated. You will be logged out.");
                    return RedirectToAction(nameof(Login));
                }

                TempData["MessageType"] = MessageType.UpdateFailed;
                TempData["Message"] = result.Errors != null && result.Errors.Any()
                    ? string.Join("; ", result.Errors)
                    : ResourceTextHelper.L("DeactivateFailedMessage", "Unable to deactivate account.");
                return RedirectToAction(nameof(Settings));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deactivating account for {User}", User?.Identity?.Name);
                TempData["MessageType"] = MessageType.UpdateFailed;
                return RedirectToAction(nameof(Settings));
            }
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ReactivateAccount()
        {
            var email = TempData.Peek("ReactivateEmail") as string;
            if (string.IsNullOrEmpty(email))
                return RedirectToAction(nameof(Login));

            return View(new ReactivateAccountViewModel { Email = email });
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("login")]
        public async Task<IActionResult> ReactivateAccount(ReactivateAccountViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            var result = await _userService.ReactivateWithCodeAsync(model.Email, model.Code);
            if (!result.Success)
            {
                ModelState.AddModelError(nameof(model.Code),
                    result.Errors?.FirstOrDefault()
                    ?? ResourceTextHelper.L("InvalidReactivationCode", "The code is invalid or has expired."));
                return View(model);
            }

            TempData.Remove("ReactivateEmail");
            TempData["MessageType"] = MessageType.Reactivated;
            return RedirectToAction(nameof(Login));
        }

        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SignOutOtherDevices()
        {
            try
            {
                var userEmail = User?.Identity?.Name;
                if (string.IsNullOrWhiteSpace(userEmail))
                {
                    TempData["MessageType"] = MessageType.UpdateFailed;
                    return RedirectToAction(nameof(Login));
                }

                var result = await _userService.SignOutOtherDevicesAsync(userEmail);

                if (!result.Success)
                {
                    _logger.LogError("Failed to sign out other devices for {User}", userEmail);
                    TempData["MessageType"] = MessageType.UpdateFailed;
                    return RedirectToAction(nameof(Settings));
                }

                await EndOtherSessionsAsync(User.FindFirstValue(ClaimTypes.NameIdentifier));

                TempData["MessageType"] = MessageType.UpdateSuccess;
                return RedirectToAction(nameof(Settings));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error signing out other devices for {User}", User?.Identity?.Name);
                TempData["MessageType"] = MessageType.UpdateFailed;
                return RedirectToAction(nameof(Settings));
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // Forgot / reset password
        // ═══════════════════════════════════════════════════════════════

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ForgotPassword()
        {
            return View();
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("login")]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            try
            {
                await _genericApiClient.PostAsync<object>(
                    "api/auth/forgot-password",
                    new { Email = model.Email });

                _logger.LogInformation("Password reset requested for {Email}", model.Email);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during password reset request for {Email}", model.Email);
            }

            // The same page whether or not the email exists or the call failed (no account discovery)
            return RedirectToAction(nameof(ForgotPasswordConfirmation), new { email = model.Email });
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ForgotPasswordConfirmation()
        {
            return View();
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ResetPassword(string token, string email)
        {
            if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(email))
            {
                _logger.LogWarning("Reset password page opened without required token/email");
                TempData["ErrorMessage"] = ResourceTextHelper.L("ResetLinkRequiredMessage", "Please use the password reset link sent to your email.");
                return RedirectToAction(nameof(ForgotPassword));
            }

            return View(new ResetPasswordViewModel { Token = token, Email = email });
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("login")]
        public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
        {
            if (!ModelState.IsValid)
                return View(model);

            try
            {
                await _genericApiClient.PostAsync<object>(
                    "api/auth/reset-password",
                    new
                    {
                        Email = model.Email,
                        Token = model.Token,
                        NewPassword = model.Password
                    });

                _logger.LogInformation("Password reset successful for {Email}", model.Email);
                TempData["MessageType"] = MessageType.UpdateSuccess;
                return RedirectToAction(nameof(ResetPasswordConfirmation));
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex, "Password reset failed for {Email}", model.Email);
                ModelState.AddModelError(string.Empty,
                    ResourceTextHelper.L("ResetPasswordFailedMessage", "Unable to reset password. The link may be invalid or expired."));
                return View(model);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception during password reset for {Email}", model.Email);
                ModelState.AddModelError(string.Empty,
                    ResourceTextHelper.L("UnexpectedErrorMessage", "An unexpected error occurred. Please try again later."));
                return View(model);
            }
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ResetPasswordConfirmation()
        {
            return View();
        }

        // ═══════════════════════════════════════════════════════════════
        // Access token refresh (called by ApiClient.js after the WebApi issued a new token)
        // ═══════════════════════════════════════════════════════════════

        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RefreshUserToken([FromBody] RefreshTokenRequest request)
        {
            try
            {
                if (string.IsNullOrEmpty(request?.AccessToken))
                {
                    return BadRequest(new { success = false, message = "AccessToken is required" });
                }

                // Read the current cookie ticket so its settings (persistent or session cookie,
                // expiry) are kept. Signing in again with new settings would turn a "do not
                // remember me" session into a persistent one.
                var current = await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);
                if (!current.Succeeded || current.Principal?.Identity is not ClaimsIdentity oldIdentity)
                {
                    return Unauthorized(new { success = false, message = "Session expired" });
                }

                var claims = oldIdentity.Claims.Where(c => c.Type != "AccessToken").ToList();
                claims.Add(new Claim("AccessToken", request.AccessToken));

                // The security stamp claim is copied with the others, so the stamp check keeps working
                var identity = new ClaimsIdentity(claims, oldIdentity.AuthenticationType, oldIdentity.NameClaimType, oldIdentity.RoleClaimType);

                await HttpContext.SignInAsync(
                    IdentityConstants.ApplicationScheme,
                    new ClaimsPrincipal(identity),
                    current.Properties);

                return Ok(new { success = true, message = "Token updated" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating token");
                return StatusCode(500, new { success = false, message = "Server error" });
            }
        }

        public class RefreshTokenRequest
        {
            public string AccessToken { get; set; }
        }

        // ═══════════════════════════════════════════════════════════════
        // Helpers
        // ═══════════════════════════════════════════════════════════════


        /// <summary>
        /// Cancels every refresh token of the user and gives THIS browser a fresh one,
        /// so the person stays signed in here while any stolen or old token stops working.
        /// </summary>
        private async Task EndOtherSessionsAsync(string? userId)
        {
            if (string.IsNullOrEmpty(userId)) return;

            try
            {
                var fresh = await _refreshTokenService.IssueRefreshTokenAsync(userId, daysValid: 7);

                Response.Cookies.Append("RefreshToken", fresh.Token, new CookieOptions
                {
                    HttpOnly = true,
                    Secure = true,
                    SameSite = SameSiteMode.None,
                    Expires = fresh.Expires
                });
            }
            catch (Exception ex)
            {
                // The password change or sign-out itself already succeeded, so only log this
                _logger.LogError(ex, "Could not replace the refresh token for user {UserId}", userId);
            }
        }
        private void SetUpdateFailed(string messageKey, string messageFallback)
        {
            TempData["MessageType"] = MessageType.UpdateFailed;
            TempData["UpdateFailedTitle"] = ResourceTextHelper.L("SaveFailedTitle", "Update Failed");
            TempData["UpdateFailedMessage"] = ResourceTextHelper.L(messageKey, messageFallback);
        }

        private void SetUpdateSucceeded(string messageKey, string messageFallback)
        {
            TempData["MessageType"] = MessageType.UpdateSuccess;
            TempData["UpdateSuccessTitle"] = ResourceTextHelper.L("UpdateSuccessTitle", "Updated Successfully.");
            TempData["UpdateSuccessMessage"] = ResourceTextHelper.L(messageKey, messageFallback);
        }

        /// <summary>Sends an account-change email when the user wants emails. A failed email never fails the update.</summary>
        private async Task NotifyAccountChangeAsync(bool notifyByEmail, string userEmail, string what, Func<Task> send)
        {
            if (!notifyByEmail) return;

            try
            {
                await send();
                _logger.LogInformation("Account change notification sent to {Email} ({What})", userEmail, what);
            }
            catch (Exception emailEx)
            {
                _logger.LogError(emailEx, "Failed to send account change notification to {Email}", userEmail);
            }
        }

        private async Task<UserDto?> LoadCurrentUserForSettingsAsync()
        {
            return await _userService.GetCurrentUserByIdentityNameAsync(User?.Identity?.Name);
        }

        /// <summary>Rebuilds the settings page around the submitted profile, filling the other tabs from the stored user.</summary>
        private async Task<AccountSettingsPageViewModel> BuildSettingsPageAsync(AccountSettingsViewModel profile, UserDto? user)
        {
            var page = new AccountSettingsPageViewModel
            {
                Profile = profile,
                Security = new AccountSecuritySettingsViewModel(),
                Notifications = user == null
                    ? new AccountNotificationSettingsViewModel()
                    : new AccountNotificationSettingsViewModel
                    {
                        NotifyByEmail = user.NotifyByEmail,
                        NotifyBySms = user.NotifyBySms,
                        NotifyShipmentStatusUpdates = user.NotifyShipmentStatusUpdates,
                        NotifyMarketing = user.NotifyMarketing
                    },
                ShippingPreferences = new AccountShippingPreferencesViewModel
                {
                    DefaultCountryId = user?.DefaultCountryId,
                    DefaultCityId = user?.DefaultCityId,
                    DefaultCarrierId = user?.DefaultCarrierId,
                    DefaultShippingPackageId = user?.DefaultShippingPackageId,
                    DefaultShippingTypeId = user?.DefaultShippingTypeId
                },
                Privacy = new AccountPrivacySettingsViewModel()
            };

            await _accountHelper.PopulateShippingPreferenceOptionsAsync(page.ShippingPreferences);
            return page;
        }
    }
}























































































































































































































































































































































































































































































































































































































