using Business.Contracts;
using Business.DTOS;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;

namespace WebApi.Services
{
    public class CurrentUserService : ICurrentUser
    {
        private const string NotAuthenticatedMessage =
            "User ID not found in claims. User might not be authenticated.";

        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IRefreshTokenRetriver _refreshTokenRetriver;

        public CurrentUserService(
            IHttpContextAccessor httpContextAccessor,
            IRefreshTokenRetriver refreshTokenRetriver)
        {
            _httpContextAccessor = httpContextAccessor;
            _refreshTokenRetriver = refreshTokenRetriver;
        }

        public Guid GetLoggedInUser()
        {
            if (TryGetUserIdFromJwt(out var jwtUserId))
                return jwtUserId;

            var refreshToken = GetRefreshTokenFromRequest();
            if (!string.IsNullOrEmpty(refreshToken))
            {
                var data = _refreshTokenRetriver.GetByToken(refreshToken).GetAwaiter().GetResult();
                if (TryGetUserIdFromActiveToken(data, out var tokenUserId))
                    return tokenUserId;
            }

            throw new InvalidOperationException(NotAuthenticatedMessage);
        }

        public async Task<Guid> GetLoggedInUserAsync()
        {
            if (TryGetUserIdFromJwt(out var jwtUserId))
                return jwtUserId;

            var refreshToken = GetRefreshTokenFromRequest();
            if (!string.IsNullOrEmpty(refreshToken))
            {
                var data = await _refreshTokenRetriver.GetByToken(refreshToken);
                if (TryGetUserIdFromActiveToken(data, out var tokenUserId))
                    return tokenUserId;
            }

            throw new InvalidOperationException(NotAuthenticatedMessage);
        }
        // Roles come from the validated JWT. If the user was identified only by a refresh token
        // there is no role claim, so this returns false: it fails closed, never open.
        public bool IsInRole(string role) =>
            _httpContextAccessor.HttpContext?.User?.IsInRole(role) ?? false;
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
    }
}