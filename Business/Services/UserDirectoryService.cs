using Business.Contracts;
using DataAccessLayer.UserModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Business.Services
{
    /// <summary>
    /// Shared by the WebApi and the UI: the answer does not depend on how the request was
    /// authenticated (cookie or JWT), it only needs the Identity user table.
    /// </summary>
    public class UserDirectoryService : IUserDirectory
    {
        private readonly UserManager<ApplicationUser> _userManager;

        public UserDirectoryService(UserManager<ApplicationUser> userManager)
        {
            _userManager = userManager;
        }

        public async Task<Dictionary<Guid, string>> GetUserDisplayNamesAsync(IEnumerable<Guid?> userIds)
        {
            var validIds = userIds.Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToList();
            if (!validIds.Any()) return new Dictionary<Guid, string>();

            var strIds = validIds.Select(id => id.ToString()).ToList();

            return await _userManager.Users
                .Where(u => strIds.Contains(u.Id))
                .Select(u => new
                {
                    u.Id,
                    DisplayName = !string.IsNullOrWhiteSpace(u.FirstName + " " + u.LastName)
                        ? (u.FirstName + " " + u.LastName).Trim()
                        : u.UserName
                })
                .ToDictionaryAsync(u => Guid.Parse(u.Id), u => u.DisplayName);
        }
    }
}