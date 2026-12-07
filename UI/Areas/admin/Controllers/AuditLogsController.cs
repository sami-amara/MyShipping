using Business.Constants;
using Business.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UI.Models;
using UI.Helpers;



namespace UI.Areas.admin.Controllers 
{
    [Area("admin")]
    [Authorize(Roles = "Admin")]   // use RoleNames.Admin if that's what UsersController uses
    public class AuditLogsController : Controller
    {
   
          private readonly AccountAuditService _auditService;
        public AuditLogsController(AccountAuditService auditService) => _auditService = auditService;

        [HttpGet]
        public async Task<IActionResult> Index(string? email = null, string? actionFilter = null, int page = 1, int pageSize = 20)
        {
            var paged = await _auditService.SearchAuditLogsAsync(email, actionFilter, page, pageSize);

            ViewBag.AvailableActions = AuditActions.All;

            return View(new AccountAuditLogsViewModel
            {
                Paged = paged,
                Pager = paged.ToPaginationInfo(windowSize: 7),
                Email = email,
                ActionFilter = actionFilter
            });
        }
    }
}