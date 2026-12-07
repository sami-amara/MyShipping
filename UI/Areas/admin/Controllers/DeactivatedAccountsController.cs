using Microsoft.AspNetCore.Mvc;
using Business.Contracts;
using Business.Services;
using Business.Constants;
using global::UI.Helpers;
using Microsoft.AspNetCore.Authorization;

namespace UI.Areas.admin.Controllers
{
   
        /// <summary>
        /// Admin page for accounts that users deactivated themselves.
        /// Shows who deactivated and when, and lets an admin reactivate an account.
        /// </summary>
        [Area("admin")]
        [Authorize(Roles = $"{RoleNames.Admin}")]
        public class DeactivatedAccountsController : Controller
        {
            private readonly IUIUserService _userService;
            private readonly AccountAuditService _auditService;
            private readonly ILogger<DeactivatedAccountsController> _logger;

            public DeactivatedAccountsController(
                IUIUserService userService,
                AccountAuditService auditService,
                ILogger<DeactivatedAccountsController> logger)
            {
                _userService = userService;
                _auditService = auditService;
                _logger = logger;
            }

            [HttpGet]
            public async Task<IActionResult> Index()
            {
                var deactivatedUsers = await _auditService.GetDeactivatedUsersAsync();
                return View(deactivatedUsers.ToList());
            }

            /// <summary>
            /// Reactivates a deactivated account (admin operation).
            /// The service writes the audit entry and the security event.
            /// </summary>
            [HttpPost]
            [ValidateAntiForgeryToken]
            public async Task<IActionResult> Reactivate(string userId, string? reason = null)
            {
                try
                {
                    var adminEmail = User.Identity?.Name ?? "unknown";

                    var result = await _userService.ReactivateUserAsync(
                        userId: userId,
                        adminEmail: adminEmail,
                        reason: reason ?? "Admin reactivation");

                    if (result.Succeeded)
                    {
                        TempData["MessageType"] = MessageType.SaveSuccess;
                    }
                    else
                    {
                        TempData["ErrorMessage"] = string.Join(", ", result.Errors.Select(e => e.Description));
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error reactivating user {UserId}", userId);
                    TempData["ErrorMessage"] = "Could not reactivate the account. Please try again.";
                }

                return RedirectToAction(nameof(Index));
            }
        }
    
}
