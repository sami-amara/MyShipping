using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using WebApi.Security;

namespace WebApi.Hubs
{
    [Authorize]  // Uses the default scheme (Bearer)
    public class NotificationHub : Hub
    {
        private readonly ILogger<NotificationHub> _logger;

        public NotificationHub(ILogger<NotificationHub> logger)
        {
            _logger = logger;
        }

        public override async Task OnConnectedAsync()
        {
            var user = Context.User;
            var userName = user?.Identity?.Name ?? "Anonymous";

            // Join the groups PaymentController sends to. Groups are decided once, at connect time,
            // so a role change only takes effect when the browser reconnects (next login/refresh).
            var userId = user?.FindFirstValue(ClaimTypes.NameIdentifier) ?? user?.FindFirstValue("sub");
            if (!string.IsNullOrEmpty(userId))
                await Groups.AddToGroupAsync(Context.ConnectionId, HubGroups.ForUser(userId));

            var isStaff = user?.IsStaff() == true;
            if (isStaff)
                await Groups.AddToGroupAsync(Context.ConnectionId, HubGroups.Staff);

            _logger.LogInformation("SignalR connected: {User} (staff: {IsStaff})", userName, isStaff);

            await Clients.Caller.SendAsync("WhoAmI", new
            {
                User = userName,
                Authenticated = user?.Identity?.IsAuthenticated ?? false
            });

            await base.OnConnectedAsync();
        }

        public async Task WhoAmI()
        {
            var name = Context.User?.Identity?.Name ?? "Anonymous";
            var claims = Context.User?.Claims
                .Select(c => $"{c.Type}: {c.Value}")
                .ToList();

            await Clients.Caller.SendAsync("WhoAmI", new
            {
                User = name,
                Claims = claims,
                Authenticated = Context.User?.Identity?.IsAuthenticated ?? false
            });
        }

        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            var userName = Context.User?.Identity?.Name ?? "Anonymous";
            _logger.LogInformation("SignalR disconnected: {User}", userName);
            await base.OnDisconnectedAsync(exception);
        }
    }
}

//using Microsoft.AspNetCore.Authorization;
//using Microsoft.AspNetCore.SignalR;

//namespace WebApi.Hubs
//{
//    [Authorize]  // ✅ Uses default scheme (Bearer)
//    public class NotificationHub : Hub
//    {
//        private readonly ILogger<NotificationHub> _logger;

//        public NotificationHub(ILogger<NotificationHub> logger)
//        {
//            _logger = logger;
//        }

//        public override async Task OnConnectedAsync()
//        {
//            var userName = Context.User?.Identity?.Name ?? "Anonymous";
//            _logger.LogInformation("✅ SignalR connected: {User}", userName);

//            // ✅ Send user info back
//            await Clients.Caller.SendAsync("WhoAmI", new
//            {
//                User = userName,
//                Authenticated = Context.User?.Identity?.IsAuthenticated ?? false
//            });

//            await base.OnConnectedAsync();
//        }

//        public async Task WhoAmI()
//        {
//            var name = Context.User?.Identity?.Name ?? "Anonymous";
//            var claims = Context.User?.Claims
//                .Select(c => $"{c.Type}: {c.Value}")
//                .ToList();

//            await Clients.Caller.SendAsync("WhoAmI", new
//            {
//                User = name,
//                Claims = claims,
//                Authenticated = Context.User?.Identity?.IsAuthenticated ?? false
//            });
//        }

//        public override async Task OnDisconnectedAsync(Exception exception)
//        {
//            var userName = Context.User?.Identity?.Name ?? "Anonymous";
//            _logger.LogInformation("❌ SignalR disconnected: {User}", userName);
//            await base.OnDisconnectedAsync(exception);
//        }



//    }
//}
