


using Business.Contracts;
using Business.DTOS;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Business.Constants;
using UI.Helpers;
using UI.Models;

namespace UI.Areas.admin.Controllers
{
    [Area("admin")]
    [Authorize(Roles = $"{RoleNames.Admin}")]
    public class UsersController : Controller
    {
        private readonly IUIUserService _userService;
        private readonly ILogger<UsersController> _logger;

        public UsersController(IUIUserService userService, ILogger<UsersController> logger)
        {
            _userService = userService;
            _logger = logger;
        }

        /// <summary>
        /// Paged, searchable list of users
        /// </summary>
        public async Task<IActionResult> Index(string? search, int page = 1, int pageSize = 10)
        {
            var paged = await _userService.GetUsersPagedAsync(search, page, pageSize);

            return View(new UsersListViewModel
            {
                Paged = paged,
                Pager = paged.ToPaginationInfo(),
                Search = search
            });
        }

        /// <summary>
        /// Edit form (also used for Create when Id is null)
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> Edit(string? id)
        {
            LoadRoles();

            var user = new UserDto();
            if (!string.IsNullOrEmpty(id))
            {
                user = await _userService.GetUserByIdAsync(id);
                if (user == null)
                {
                    TempData["MessageType"] = MessageType.NotFound;
                    return RedirectToAction(nameof(Index));
                }
            }

            return View(user);
        }

        /// <summary>
        /// Save user (Create or Update)
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Save(UserDto userDto)
        {
            TempData["MessageType"] = null;
            var isNew = userDto.Id == Guid.Empty;

            if (!isNew)
            {
                // Editing never changes the password
                ModelState.Remove("Password");
                ModelState.Remove("ConfirmPassword");
            }
            else if (string.IsNullOrWhiteSpace(userDto.Password))
            {
                ModelState.AddModelError("Password", "Password is required.");
            }

            if (!ModelState.IsValid)
            {
                LoadRoles();
                return View("Edit", userDto);
            }

            try
            {
                var adminEmail = User.Identity?.Name ?? "unknown";

                if (isNew)
                {
                    var created = await _userService.CreateUserByAdminAsync(userDto, adminEmail);
                    if (!created.Success)
                    {
                        AddErrorsToModelState(created.Errors);
                        LoadRoles();
                        return View("Edit", userDto);
                    }

                    TempData["MessageType"] = MessageType.SaveSuccess;
                }
                else
                {
                    var updated = await _userService.UpdateUserAsync(userDto.Id.ToString(), userDto);
                    if (!updated.Success)
                    {
                        AddErrorsToModelState(updated.Errors);
                        LoadRoles();
                        return View("Edit", userDto);
                    }

                    if (!string.IsNullOrEmpty(userDto.Role))
                    {
                        var roleResult = await _userService.ChangeUserRoleAsync(userDto.Id.ToString(), userDto.Role, adminEmail);
                        if (!roleResult.Succeeded)
                        {
                            // The details were saved; only the role change was refused
                            TempData["ErrorMessage"] = string.Join(" ", roleResult.Errors.Select(e => e.Description));
                            return RedirectToAction(nameof(Index));
                        }
                    }

                    TempData["MessageType"] = MessageType.UpdateSuccess;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error saving user {UserId}", userDto.Id);
                TempData["MessageType"] = isNew ? MessageType.SaveFailed : MessageType.UpdateFailed;
            }

            return RedirectToAction(nameof(Index));
        }

        /// <summary>
        /// Lock user account
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Lock(string id, string? search, int page = 1)
        {
            try
            {
                var adminEmail = User.Identity?.Name ?? "unknown";
                var result = await _userService.LockUserAsync(id, adminEmail);

                if (result.Succeeded)
                    TempData["MessageType"] = MessageType.LockedSuccess;
                else
                    TempData["ErrorMessage"] = string.Join(" ", result.Errors.Select(e => e.Description));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error locking user {UserId}", id);
                TempData["MessageType"] = MessageType.LockedFaild;
            }

            // Come back to the same page and search the admin was on
            return RedirectToAction(nameof(Index), new { search, page });
        }

        /// <summary>
        /// Unlock user account
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Unlock(string id, string? search, int page = 1)
        {
            try
            {
                var adminEmail = User.Identity?.Name ?? "unknown";
                var result = await _userService.UnlockUserAsync(id, adminEmail);

                if (result.Succeeded)
                    TempData["MessageType"] = MessageType.UnlockedSuccess;
                else
                    TempData["ErrorMessage"] = string.Join(" ", result.Errors.Select(e => e.Description));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error unlocking user {UserId}", id);
                TempData["MessageType"] = MessageType.UnlockedFaild;
            }

            return RedirectToAction(nameof(Index), new { search, page });
        }

        private void AddErrorsToModelState(IEnumerable<string>? errors)
        {
            foreach (var error in errors ?? Enumerable.Empty<string>())
            {
                var parts = error.Split(':', 2);
                if (parts.Length == 2) ModelState.AddModelError(parts[0], parts[1]);
                else ModelState.AddModelError(string.Empty, error);
            }
        }

        /// <summary>
        /// Roles shown in the Edit form dropdown
        /// </summary>
        private void LoadRoles()
        {
            ViewBag.Roles = new List<string>
            {
                RoleNames.Admin,
                RoleNames.Reviewer,
                RoleNames.Operation,
                RoleNames.OperationManager,
                RoleNames.User
            };
        }
    }
}























