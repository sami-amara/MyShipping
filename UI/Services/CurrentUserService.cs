using Business.Contracts;
using System.Security.Claims;

namespace UI.Services
{
    /// <summary>
    /// UI implementation of ICurrentUser: the user id comes from the NameIdentifier claim of the
    /// login cookie. It depends only on IHttpContextAccessor, so it can never take part in a DI cycle.
    /// (The WebApi has its own CurrentUserService that reads the JWT or the refresh token.)
    /// </summary>
    public class CurrentUserService : ICurrentUser
    {
        private readonly IHttpContextAccessor _httpContextAccessor;

        public CurrentUserService(IHttpContextAccessor httpContextAccessor)
        {
            _httpContextAccessor = httpContextAccessor;
        }

        /// <summary>Throws InvalidOperationException when nobody is logged in, so a missing user can never be saved silently as CreatedBy.</summary>
        public Guid GetLoggedInUser()
        {
            var claim = _httpContextAccessor.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier);

            if (!Guid.TryParse(claim, out var userId))
                throw new InvalidOperationException("User ID not found in claims. User might not be authenticated.");

            return userId;
        }

        public Task<Guid> GetLoggedInUserAsync() => Task.FromResult(GetLoggedInUser());

        public bool IsInRole(string role) =>
            _httpContextAccessor.HttpContext?.User?.IsInRole(role) ?? false;
    }
}














//using Business.Contracts;
//using System.Security.Claims;

//namespace UI.Services
//{
//    /// <summary>
//    /// UI implementation of ICurrentUser: the user id comes from the NameIdentifier claim of the
//    /// login cookie. It depends only on IHttpContextAccessor, so it can never take part in a DI cycle.
//    /// (The WebApi has its own CurrentUserService that reads the JWT or the refresh token.)
//    /// </summary>
//    public class CurrentUserService : ICurrentUser
//    {
//        private readonly IHttpContextAccessor _httpContextAccessor;

//        public CurrentUserService(IHttpContextAccessor httpContextAccessor)
//        {
//            _httpContextAccessor = httpContextAccessor;
//        }

//        /// <summary>Throws InvalidOperationException when nobody is logged in, so a missing user can never be saved silently as CreatedBy.</summary>
//        public Guid GetLoggedInUser()
//        {
//            var claim = _httpContextAccessor.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier);

//            if (!Guid.TryParse(claim, out var userId))
//                throw new InvalidOperationException("User ID not found in claims. User might not be authenticated.");

//            return userId;
//        }

//        public Task<Guid> GetLoggedInUserAsync() => Task.FromResult(GetLoggedInUser());
//    }
//}


