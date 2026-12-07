using Business.DTOS;
using Microsoft.AspNetCore.Identity;
using System.Security.Claims;
using System.Threading.Tasks;

namespace Business.Contracts
{
    /// <summary>
    /// WebApi-specific user service contract.
    /// Extends IUserService with WebApi-only methods for email confirmation,
    /// password management, and forgot password flows.
    /// 
    /// KEY DIFFERENCE from IUIUserService:
    /// - WebApi handles email confirmation with welcome email send
    /// - WebApi sends forgot password emails directly
    /// - WebApi logs password changes with security audit trail
    /// - WebApi includes email sender parameter for sending confirmations
    /// 
    /// NOT used by UI - UI has its own IUIUserService contract
    /// with different account management methods.
    /// 
    /// IMPLEMENTATION: WebApi/Services/UserService.cs
    /// </summary>
    public interface IWebApiUserService : IUserService
    {
   
        Task ForgotPasswordAsync(string email, string uiResetPasswordUrl);
        Task<IdentityResult> ConfirmEmailAsync(string userId, string token, IEmailSender emailSender);
        Task<(Claim[] Claims, UserDto User)> GetClaimsAsync(string email);
        Task<Claim[]> GetClaimsByIdAsync(string userId);
        Task<UserResultDto> RegisterAsync(UserDto userDto, Business.Contracts.IEmailSender emailSender, string uiBaseUrl = "https://localhost:7065");
    }
}
