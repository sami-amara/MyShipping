using Business.DTOS;
using DataAccessLayer.Model;
using Microsoft.AspNetCore.Identity;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;

namespace Business.Contracts
{
    public interface IUIUserService : IUserService
    {



      
        Task<UserResultDto> RegisterAsync(UserDto registerDto, Func<string, string, string> buildConfirmationLink);
        Task<UserDto?> GetCurrentUserByIdentityNameAsync(string? identityName);
        Task<PersonalDataExportDto> BuildPersonalDataExportAsync(string? identityName);
        Task<AccountOperationResultDto> DeactivateCurrentUserAccountAsync(string? identityName);
        Task<AccountOperationResultDto> SignOutOtherDevicesAsync(string email);
        Task<IdentityResult> ReactivateUserAsync(string userId, string adminEmail, string? reason = null);
        Task<IdentityResult> LockUserAsync(string userId, string adminEmail, string? reason = null);
        Task<IdentityResult> UnlockUserAsync(string userId, string adminEmail, string? reason = null);
        Task<UserResultDto> ReactivateWithCodeAsync(string email, string code);
        Task<PagedResult<UserListItemDto>> GetUsersPagedAsync(string? search, int page, int pageSize);
        Task<UserResultDto> CreateUserByAdminAsync(UserDto userDto, string adminEmail);
        Task<IdentityResult> ChangeUserRoleAsync(string userId, string newRole, string adminEmail);
        Task<ClaimsPrincipal> CreateLoginPrincipalAsync(string email, string accessToken);
        Task<IdentityResult> ConfirmEmailAsync(string userId, string token);
        Task ResendConfirmationAsync(string email, Func<string, string, string> buildConfirmationLink);


    }
}
