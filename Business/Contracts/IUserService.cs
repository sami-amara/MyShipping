using Business.DTOS;
using DataAccessLayer.UserModels;
using Domains;
using Microsoft.AspNetCore.Identity;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Business.Contracts
{
    
    public interface IUserService
    {
       
        Task<UserResultDto> LoginAsync(LoginDto loginDto);
        Task LogoutAsync();
        Task<UserDto> GetUserByIdAsync(string id);
        Task<UserDto> GetUserByEmailAsync(string email);
        Task<IEnumerable<UserDto>> GetAllUsersAsync();
        Task<Guid> GetLoggedInUserAsync();
        Guid GetLoggedInUser();
        Task<ApplicationUser> FindByEmailAsync(string email);
        Task<string> GeneratePasswordResetTokenAsync(ApplicationUser user);
        Task<IdentityResult> ResetPasswordAsync(string email, string token, string newPassword);
        Task<UserResultDto> UpdateUserAsync(string userId, UserDto userDto);
        Task<IdentityResult> ChangeUserRoleAsync(string userId, string newRole);
        Task<IdentityResult> ChangePasswordAsync(string email, string currentPassword, string newPassword);
       // Task<Dictionary<Guid, string>> GetUserDisplayNamesAsync(IEnumerable<Guid?> userIds);
        Task<bool> IsAccountUsableAsync(string userId);
    }
}
