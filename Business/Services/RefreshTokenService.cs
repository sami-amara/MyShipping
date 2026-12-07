
using AutoMapper;
using Business.Constants;
using Business.Contracts;
using Business.DTOS;
using DataAccessLayer.Contracts;
using DataAccessLayer.Repositories;
using Domains;
using Microsoft.Extensions.Configuration;
using System.Security.Cryptography;

namespace Business.Services
{
    public class RefreshTokenService : BaseService<TbRefreshToken, RefreshTokenDto>, IRefreshToken
    {
        private const int DefaultRefreshTokenDays = 7;
        private const int ActiveState = 1;
        private const int RevokedState = 2;

        // BaseService keeps its own copies private, so this class keeps its own too.
        private readonly IGenericRepository<TbRefreshToken> _repository;
        private readonly IMapper _mapper;
        private readonly IConfiguration _configuration;

        // currentUser is only passed up to BaseService (it stamps CreatedBy / UpdatedBy).
        // The unitOfWork parameter is no longer used here: delete it (and its DI argument in any
        // test that builds this class by hand) when you are ready.
        public RefreshTokenService(IGenericRepository<TbRefreshToken> repository, IMapper mapper,
            ICurrentUser currentUser, IUnitOfWork unitOfWork, IConfiguration configuration)
            : base(repository, mapper, currentUser)
        {
            _repository = repository;
            _mapper = mapper;
            _configuration = configuration;
        }
    
        /// <summary>Lifetime of a new refresh token: the given value, else the configured one, else 7 days.</summary>
        private int ResolveDaysValid(int daysValid)
        {
            if (daysValid != 0) return daysValid;

            var configured = _configuration.GetValue<int>("JwtSettings:RefreshTokenExpirationDays");
            return configured == 0 ? DefaultRefreshTokenDays : configured;
        }

        // Generate a secure, URL-safe refresh token
        private static string GenerateSecureToken(int size = 64)
        {
            var bytes = RandomNumberGenerator.GetBytes(size);
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
     
        private RefreshTokenDto NewTokenDto(string userId, int daysValid) => new()
        {
            Token = GenerateSecureToken(64),
            UserId = userId,
            Expires = DateTime.UtcNow.AddDays(daysValid),
            CurrentState = ActiveState,
            CreatedAt = DateTime.UtcNow
        };

        /// <summary>Revokes the user's active tokens, then stores the given one.</summary>
        public async Task<bool> RefreshToken(RefreshTokenDto tokenDto)
        {
            var tokenList = await _repository.GetList(r => r.UserId == tokenDto.UserId && r.CurrentState == ActiveState);
            foreach (var userRefreshToken in tokenList)
            {
                await _repository.ChangeStatus(userRefreshToken.Id, Guid.Parse(tokenDto.UserId), RevokedState);
            }

            var dbTokens = _mapper.Map<RefreshTokenDto, TbRefreshToken>(tokenDto);
            await _repository.Add(dbTokens);
            return true;
        }

        /// <summary>Issues a new refresh token for a user and revokes the user's other active tokens.</summary>
        public async Task<RefreshTokenDto> IssueRefreshTokenAsync(string userId, string createdBy = null, int daysValid = 0)
        {
            if (string.IsNullOrEmpty(userId)) throw new ArgumentNullException(nameof(userId));

            daysValid = ResolveDaysValid(daysValid);

            var existing = await _repository.GetList(r => r.UserId == userId && r.CurrentState == ActiveState);
            foreach (var tok in existing)
            {
                await _repository.ChangeStatus(tok.Id, Guid.Parse(userId), RevokedState);
            }

            var dbToken = _mapper.Map<RefreshTokenDto, TbRefreshToken>(NewTokenDto(userId, daysValid));
            await _repository.Add(dbToken);
            return _mapper.Map<TbRefreshToken, RefreshTokenDto>(dbToken);
        }
   

        /// <summary>Validates an incoming refresh token and rotates it (revoke old, issue new).</summary>
        public async Task<RefreshTokenDto> RotateRefreshTokenAsync(string userId, string incomingRefreshToken, string createdBy = null, int daysValid = 0)
        {
            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(incomingRefreshToken))
                return null;

            daysValid = ResolveDaysValid(daysValid);

            var matches = await _repository.GetList(r => r.UserId == userId && r.Token == incomingRefreshToken && r.CurrentState == ActiveState);
            var match = matches?.FirstOrDefault();
            if (match == null)
            {
                // token invalid or already revoked
                return null;
            }

            await _repository.ChangeStatus(match.Id, Guid.Parse(userId), RevokedState);
            return await IssueRefreshTokenAsync(userId, createdBy, daysValid);
        }
   
        /// <summary>Finds the user id for an active refresh token.</summary>
        //public async Task<string> GetUserIdByTokenAsync(string refreshToken)
        //{
        //    if (string.IsNullOrEmpty(refreshToken)) return null;

        //    var matches = await _repository.GetList(r => r.Token == refreshToken && r.CurrentState == ActiveState);
        //    return matches?.FirstOrDefault()?.UserId;
        //}
   
        //public async Task<List<RefreshTokenDto>> GetAllUserTokensAsync(string userId)
        //{
        //    if (string.IsNullOrEmpty(userId))
        //        return new List<RefreshTokenDto>();

        //    var tokens = await _repository.GetList(r => r.UserId == userId);
        //    return _mapper.Map<List<TbRefreshToken>, List<RefreshTokenDto>>(tokens);
        //}

        //public async Task UpdateTokenAsync(RefreshTokenDto tokenDto)
        //{
        //    if (tokenDto == null || tokenDto.Id == Guid.Empty)
        //        return;

        //    var existingToken = await _repository.GetById(tokenDto.Id);
        //    if (existingToken != null)
        //    {
        //        existingToken.CurrentState = tokenDto.CurrentState;
        //        existingToken.RevokedAt = tokenDto.RevokedAt;
        //        existingToken.RevokedReason = tokenDto.RevokedReason;

        //        await _repository.Update(existingToken);
        //    }
        //}

        /// <summary>Revokes every active token of a user (security incident, logout, password reset).</summary>
        public async Task RevokeAllUserTokensAsync(string userId, string reason = "Security alert")
        {
            if (string.IsNullOrEmpty(userId))
                return;

            var activeTokens = await _repository.GetList(r => r.UserId == userId && r.CurrentState == ActiveState);
            foreach (var token in activeTokens)
            {
                await _repository.UpdateFields(token.Id, t =>
                {
                    t.CurrentState = RevokedState;
                    t.RevokedAt = DateTime.UtcNow;
                    t.RevokedReason = reason;
                });
            }
        }

        /// <summary>
        /// Rotation used by the refresh endpoint. The old token is marked revoked with reason
        /// RefreshTokenReasons.Rotated, which is how a later reuse of it is recognised as theft.
        /// </summary>
        public async Task<RefreshTokenDto> RotateRefreshTokenWithTrackingAsync(
            string userId,
            string incomingRefreshToken,
            int daysValid = 0)
        {
            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(incomingRefreshToken))
                return null;

            daysValid = ResolveDaysValid(daysValid);

            var matches = await _repository.GetList(r =>
                r.UserId == userId &&
                r.Token == incomingRefreshToken &&
                r.CurrentState == ActiveState);
            var match = matches?.FirstOrDefault();
            if (match == null)
            {
                // Token invalid or already revoked
                return null;
            }

            await _repository.UpdateFields(match.Id, token =>
            {
                token.CurrentState = RevokedState;
                token.RevokedAt = DateTime.UtcNow;
                token.RevokedReason = RefreshTokenReasons.Rotated;
            });

            var dbToken = _mapper.Map<RefreshTokenDto, TbRefreshToken>(NewTokenDto(userId, daysValid));
            await _repository.Add(dbToken);
            return _mapper.Map<TbRefreshToken, RefreshTokenDto>(dbToken);
        }
    }
}

//        public async Task<RefreshTokenDto> RotateRefreshTokenWithTrackingAsync(
//            string userId,
//            string incomingRefreshToken,
//            int daysValid = 0)
//        {
//            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(incomingRefreshToken))
//                return null;

//            // ✅ Read refresh token expiration from configuration (default to 7 if not set)
//            if (daysValid == 0)
//            {
//                daysValid = _configuration.GetValue<int>("JwtSettings:RefreshTokenExpirationDays");
//                if (daysValid == 0)
//                {
//                    daysValid = 7; // Fallback default
//                }
//            }

//            // Find the matching token (active);
//            var matches = await _repository.GetList(r =>
//                r.UserId == userId &&
//                r.Token == incomingRefreshToken &&
//                r.CurrentState == 1);
//            var match = matches?.FirstOrDefault();
//            if (match == null)
//            {
//                // Token invalid or already revoked
//                return null;
//            }

//            // ? Revoke the matched token with timestamp
//            await _repository.UpdateFields(match.Id, token =>
//            {
//                token.CurrentState = 2;
//                token.RevokedAt = DateTime.UtcNow;
//                token.RevokedReason = RefreshTokenReasons.Rotated;
//                //token.RevokedReason = "Token rotated";
//            });
//            // ? Issue a new refresh token
//            var newTokenDto = new RefreshTokenDto
//            {
//                Token = GenerateSecureToken(64),
//                UserId = userId,
//                Expires = DateTime.UtcNow.AddDays(daysValid),
//                CurrentState = 1,
//                CreatedAt = DateTime.UtcNow
//            };

//            var dbToken = _mapper.Map<RefreshTokenDto, TbRefreshToken>(newTokenDto);
//            await _repository.Add(dbToken);
//            var resultDto = _mapper.Map<TbRefreshToken, RefreshTokenDto>(dbToken);
//            return resultDto;
//        }

//    }
















//using AutoMapper;
//using Business.Constants;
//using Business.Contracts;
//using Business.DTOS;
//using Business.Services;
//using DataAccessLayer.Contracts; // Add this line
//using DataAccessLayer.Repositories;
//using Domains;
//using Microsoft.Extensions.Configuration;
//using Microsoft.IdentityModel.Tokens;
//using System;
//using System.Collections.Generic;
//using System.Security.Cryptography;


//namespace Business.Services
//{


//    public class RefreshTokenService : BaseService<TbRefreshToken, RefreshTokenDto>, IRefreshToken
//    {



//        private readonly IGenericRepository<TbRefreshToken> _repository;
//        private readonly IMapper _mapper;
//        private readonly string _secretKey;
//        private readonly IUnitOfWork _unitOfWork;
//        private readonly IConfiguration _configuration;

//        public RefreshTokenService(IGenericRepository<TbRefreshToken> repository, IMapper mapper,
//            IUserService userService, IUnitOfWork unitOfWork, IConfiguration configuration)
//            : base(repository, mapper, userService)
//        {
//            _mapper = mapper;
//            _repository = repository;
//            _secretKey = configuration["SecretKey"] ?? string.Empty;
//            _unitOfWork = unitOfWork;
//            _configuration = configuration;
//        }


//        public async Task<bool> RefreshToken(RefreshTokenDto tokenDto)
//        {


//            // Revoke existing refresh tokens for the user
//            var TokenList = await _repository.GetList(r => r.UserId == tokenDto.UserId && r.CurrentState == 1);
//            foreach (var userRefreshToken in TokenList)
//            {
//               await _repository.ChangeStatus(userRefreshToken.Id, Guid.Parse(tokenDto.UserId), 2);
//            }

//            var dbTokens = _mapper.Map<RefreshTokenDto, TbRefreshToken>(tokenDto);
//            await _repository.Add(dbTokens);
//            return true;


//        }

//        // ? NEW: Async version



//        // Generate a secure refresh token (URL-safe);
//        private static string GenerateSecureToken(int size = 64)
//        {
//            var bytes = RandomNumberGenerator.GetBytes(size);
//            // Base64 URL safe
//            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
//        }

//        //// Issue a new refresh token for a user (revokes current active tokens);
//        public async Task<RefreshTokenDto> IssueRefreshTokenAsync(string userId, string createdBy = null, int daysValid = 0)
//        {
//            if (string.IsNullOrEmpty(userId)) throw new ArgumentNullException(nameof(userId));

//            // ✅ Read refresh token expiration from configuration (default to 7 if not set)
//            if (daysValid == 0)
//            {
//                daysValid = _configuration.GetValue<int>("JwtSettings:RefreshTokenExpirationDays");
//                if (daysValid == 0)
//                {
//                    daysValid = 7; // Fallback default
//                }
//            }

//            // Revoke existing active tokens for the user
//            var existing = await _repository.GetList(r => r.UserId == userId && r.CurrentState == 1);
//            foreach (var tok in existing)
//            {
//                await _repository.ChangeStatus(tok.Id, Guid.Parse(userId), 2); // 2 = revoked
//            }

//            var newTokenDto = new RefreshTokenDto
//            {
//                Token = GenerateSecureToken(64),
//                UserId = userId,
//                Expires = DateTime.UtcNow.AddDays(daysValid),
//                CurrentState = 1 // 1 = active
//            };

//            var dbToken = _mapper.Map<RefreshTokenDto, TbRefreshToken>(newTokenDto);
//            await _repository.Add(dbToken);
//            // Map back the stored entity (if repository sets Id);
//            var resultDto = _mapper.Map<TbRefreshToken, RefreshTokenDto>(dbToken);
//            return resultDto;
//        }

//        //Validate incoming refresh token and rotate(revoke old, issue new);
//        public async Task<RefreshTokenDto> RotateRefreshTokenAsync(string userId, string incomingRefreshToken, string createdBy = null, int daysValid = 0)
//        {
//            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(incomingRefreshToken))
//                return null;

//            // ✅ Read refresh token expiration from configuration (default to 7 if not set)
//            if (daysValid == 0)
//            {
//                daysValid = _configuration.GetValue<int>("JwtSettings:RefreshTokenExpirationDays");
//                if (daysValid == 0)
//                {
//                    daysValid = 7; // Fallback default
//                }
//            }

//            // Find the matching token (active);
//            var matches = await _repository.GetList(r => r.UserId == userId && r.Token == incomingRefreshToken && r.CurrentState == 1);
//            var match = matches?.FirstOrDefault();
//            if (match == null)
//            {
//                // token invalid or already revoked
//                return null;
//            }

//            // Revoke the matched token
//            await _repository.ChangeStatus(match.Id, Guid.Parse(userId), 2);
//            // Issue a new refresh token
//            var newRefresh = await IssueRefreshTokenAsync(userId, createdBy, daysValid);
//            return newRefresh;
//        }

//        // Find user id for a given refresh token (active);
//        public async Task<string> GetUserIdByTokenAsync(string refreshToken)
//        {
//            if (string.IsNullOrEmpty(refreshToken)) return null;

//            var matches = await _repository.GetList(r => r.Token == refreshToken && r.CurrentState == 1);
//            var match = matches?.FirstOrDefault();
//            return match?.UserId;
//        }



//         //? ADD THIS: Get all tokens for a user
//        public async Task<List<RefreshTokenDto>> GetAllUserTokensAsync(string userId)
//        {
//            if (string.IsNullOrEmpty(userId))
//                return new List<RefreshTokenDto>();
//            var tokens = await _repository.GetList(r => r.UserId == userId);
//            return _mapper.Map<List<TbRefreshToken>, List<RefreshTokenDto>>(tokens);
//        }

//        //? ADD THIS: Update a specific token(for adding revocation timestamp);
//        public async Task UpdateTokenAsync(RefreshTokenDto tokenDto)
//        {
//            if (tokenDto == null || tokenDto.Id == Guid.Empty)
//                return;

//            var existingToken = await _repository.GetById(tokenDto.Id);
//            if (existingToken != null)
//            {
//                existingToken.CurrentState = tokenDto.CurrentState;
//                existingToken.RevokedAt = tokenDto.RevokedAt;
//                existingToken.RevokedReason = tokenDto.RevokedReason;

//                await _repository.Update(existingToken);
//            }
//        }

//        // ? ADD THIS: Revoke all active tokens for a user (security incident);
//        public async Task RevokeAllUserTokensAsync(string userId, string reason = "Security alert")
//        {
//            if (string.IsNullOrEmpty(userId))
//                return;

//            var activeTokens = await _repository.GetList(r => r.UserId == userId && r.CurrentState == 1);
//            foreach (var token in activeTokens)
//            {
//                await _repository.UpdateFields(token.Id, t =>
//                {
//                    t.CurrentState = 2; // Revoked
//                    t.RevokedAt = DateTime.UtcNow;
//                    t.RevokedReason = reason;
//                });
//            }
//        }

//        // ? ADD THIS: Enhanced version of RotateRefreshTokenAsync with revocation tracking
//        public async Task<RefreshTokenDto> RotateRefreshTokenWithTrackingAsync(
//            string userId,
//            string incomingRefreshToken,
//            int daysValid = 0)
//        {
//            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(incomingRefreshToken))
//                return null;

//            // ✅ Read refresh token expiration from configuration (default to 7 if not set)
//            if (daysValid == 0)
//            {
//                daysValid = _configuration.GetValue<int>("JwtSettings:RefreshTokenExpirationDays");
//                if (daysValid == 0)
//                {
//                    daysValid = 7; // Fallback default
//                }
//            }

//            // Find the matching token (active);
//            var matches = await _repository.GetList(r =>
//                r.UserId == userId &&
//                r.Token == incomingRefreshToken &&
//                r.CurrentState == 1);
//            var match = matches?.FirstOrDefault();
//            if (match == null)
//            {
//                // Token invalid or already revoked
//                return null;
//            }

//            // ? Revoke the matched token with timestamp
//            await _repository.UpdateFields(match.Id, token =>
//            {
//                token.CurrentState = 2;
//                token.RevokedAt = DateTime.UtcNow;
//                token.RevokedReason = RefreshTokenReasons.Rotated;
//                //token.RevokedReason = "Token rotated";
//            });
//            // ? Issue a new refresh token
//            var newTokenDto = new RefreshTokenDto
//            {
//                Token = GenerateSecureToken(64),
//                UserId = userId,
//                Expires = DateTime.UtcNow.AddDays(daysValid),
//                CurrentState = 1,
//                CreatedAt = DateTime.UtcNow
//            };

//            var dbToken = _mapper.Map<RefreshTokenDto, TbRefreshToken>(newTokenDto);
//            await _repository.Add(dbToken);
//            var resultDto = _mapper.Map<TbRefreshToken, RefreshTokenDto>(dbToken);
//            return resultDto;
//        }

//    }

//}