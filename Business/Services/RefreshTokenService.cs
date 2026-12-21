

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

        private readonly IGenericRepository<TbRefreshToken> _repository;
        private readonly IMapper _mapper;
        private readonly IConfiguration _configuration;
        private readonly IRefreshTokenRepository _tokenRepository;
        public RefreshTokenService(IGenericRepository<TbRefreshToken> repository, IMapper mapper,
            ICurrentUser currentUser, IRefreshTokenRepository tokenRepository,
            IUnitOfWork unitOfWork, IConfiguration configuration)
            : base(repository, mapper, currentUser)
        {
            _repository = repository;
            _mapper = mapper;
            _configuration = configuration;
            _tokenRepository = tokenRepository;
        }
        
  

      

        /// <summary>Lifetime of a new refresh token: the given value, else the configured one, else 7 days.</summary>
        private int ResolveDaysValid(int daysValid)
        {
            if (daysValid != 0) return daysValid;

            var configured = _configuration.GetValue<int>("JwtSettings:RefreshTokenExpirationDays");
            return configured == 0 ? DefaultRefreshTokenDays : configured;
        }
      
        private static string GenerateSecureToken(int size = 64)
        {
            var bytes = RandomNumberGenerator.GetBytes(size);
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
     
        /// <summary>
        /// Creates a token, stores ONLY its hash, and returns the real token once so the caller can
        /// put it in the cookie. After this method returns, the real token exists nowhere on the server.
        /// </summary>
        private async Task<RefreshTokenDto> StoreNewTokenAsync(string userId, int daysValid)
        {
            var rawToken = GenerateSecureToken();
            var now = DateTime.UtcNow;

            var entity = new TbRefreshToken
            {
                TokenHash = RefreshTokenHasher.Hash(rawToken),
                UserId = userId,
                Expires = now.AddDays(daysValid),
                CurrentState = ActiveState,
                CreatedDate = now
            };
            await _repository.Add(entity);

            return new RefreshTokenDto
            {
                Token = rawToken,
                UserId = userId,
                Expires = entity.Expires,
                CurrentState = ActiveState,
                CreatedAt = now
            };
        }
        

        /// <summary>Revokes the user's active tokens, then stores the given token (as a hash).</summary>
        public async Task<bool> RefreshToken(RefreshTokenDto tokenDto)
        {
            await RevokeAllUserTokensAsync(tokenDto.UserId, "Replaced by new login");

            var entity = _mapper.Map<RefreshTokenDto, TbRefreshToken>(tokenDto);
            entity.TokenHash = RefreshTokenHasher.Hash(tokenDto.Token);
            await _repository.Add(entity);
            return true;
        }
       
        /// <summary>Issues a new refresh token (single-session design: older active tokens are revoked).</summary>
        public async Task<RefreshTokenDto> IssueRefreshTokenAsync(string userId, string createdBy = null, int daysValid = 0)
        {
            if (string.IsNullOrEmpty(userId)) throw new ArgumentNullException(nameof(userId));

            await RevokeAllUserTokensAsync(userId, "Replaced by new login");
            return await StoreNewTokenAsync(userId, ResolveDaysValid(daysValid));
        }

        /// <summary>Older entry point; same behaviour as RotateRefreshTokenWithTrackingAsync.</summary>
        public Task<RefreshTokenDto> RotateRefreshTokenAsync(string userId, string incomingRefreshToken, string createdBy = null, int daysValid = 0)
            => RotateRefreshTokenWithTrackingAsync(userId, incomingRefreshToken, daysValid);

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
        /// 
        public async Task<RefreshTokenDto> RotateRefreshTokenWithTrackingAsync(
        string userId,
        string incomingRefreshToken,
        int daysValid = 0)
        {
            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(incomingRefreshToken))
                return null;
           

            var hash = RefreshTokenHasher.Hash(incomingRefreshToken);
            var match = await _repository.GetFirstOrDefault(r =>
                r.UserId == userId &&
                r.TokenHash == hash &&
                r.CurrentState == ActiveState);
         
            if (match == null)
                return null;   // invalid or already revoked

            // "Revoke it only if it is still active" as ONE database command.
            // If two requests arrive together, only one of them gets true here.
            var iWon = await _tokenRepository.TryRevokeActiveAsync(match.Id, RefreshTokenReasons.Rotated);
            if (!iWon)
                return null;   // another request rotated this token a moment ago

            return await StoreNewTokenAsync(userId, ResolveDaysValid(daysValid));
        }

        //public async Task<RefreshTokenDto> RotateRefreshTokenWithTrackingAsync(
        //    string userId,
        //    string incomingRefreshToken,
        //    int daysValid = 0)
        //{
        //    if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(incomingRefreshToken))
        //        return null;

        //    var hash = RefreshTokenHasher.Hash(incomingRefreshToken);
        //    var match = await _repository.GetFirstOrDefault(r =>
        //        r.UserId == userId &&
        //        r.TokenHash == hash &&
        //        r.CurrentState == ActiveState);

        //    if (match == null)
        //        return null;   // invalid or already revoked

        //    await _repository.UpdateFields(match.Id, token =>
        //    {
        //        token.CurrentState = RevokedState;
        //        token.RevokedAt = DateTime.UtcNow;
        //        token.RevokedReason = RefreshTokenReasons.Rotated;
        //    });

        //    return await StoreNewTokenAsync(userId, ResolveDaysValid(daysValid));
        //}
    }
}














//using AutoMapper;
//using Business.Constants;
//using Business.Contracts;
//using Business.DTOS;
//using DataAccessLayer.Contracts;
//using DataAccessLayer.Repositories;
//using Domains;
//using Microsoft.Extensions.Configuration;
//using System.Security.Cryptography;

//namespace Business.Services
//{
//    public class RefreshTokenService : BaseService<TbRefreshToken, RefreshTokenDto>, IRefreshToken
//    {
//        private const int DefaultRefreshTokenDays = 7;
//        private const int ActiveState = 1;
//        private const int RevokedState = 2;

//        // BaseService keeps its own copies private, so this class keeps its own too.
//        private readonly IGenericRepository<TbRefreshToken> _repository;
//        private readonly IMapper _mapper;
//        private readonly IConfiguration _configuration;

//        // currentUser is only passed up to BaseService (it stamps CreatedBy / UpdatedBy).
//        // The unitOfWork parameter is no longer used here: delete it (and its DI argument in any
//        // test that builds this class by hand) when you are ready.
//        public RefreshTokenService(IGenericRepository<TbRefreshToken> repository, IMapper mapper,
//            ICurrentUser currentUser, IUnitOfWork unitOfWork, IConfiguration configuration)
//            : base(repository, mapper, currentUser)
//        {
//            _repository = repository;
//            _mapper = mapper;
//            _configuration = configuration;
//        }

//        /// <summary>Lifetime of a new refresh token: the given value, else the configured one, else 7 days.</summary>
//        private int ResolveDaysValid(int daysValid)
//        {
//            if (daysValid != 0) return daysValid;

//            var configured = _configuration.GetValue<int>("JwtSettings:RefreshTokenExpirationDays");
//            return configured == 0 ? DefaultRefreshTokenDays : configured;
//        }

//        // Generate a secure, URL-safe refresh token
//        private static string GenerateSecureToken(int size = 64)
//        {
//            var bytes = RandomNumberGenerator.GetBytes(size);
//            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
//        }

//        private RefreshTokenDto NewTokenDto(string userId, int daysValid) => new()
//        {
//            Token = GenerateSecureToken(64),
//            UserId = userId,
//            Expires = DateTime.UtcNow.AddDays(daysValid),
//            CurrentState = ActiveState,
//            CreatedAt = DateTime.UtcNow
//        };

//        /// <summary>Revokes the user's active tokens, then stores the given one.</summary>
//        public async Task<bool> RefreshToken(RefreshTokenDto tokenDto)
//        {
//            var tokenList = await _repository.GetList(r => r.UserId == tokenDto.UserId && r.CurrentState == ActiveState);
//            foreach (var userRefreshToken in tokenList)
//            {
//                await _repository.ChangeStatus(userRefreshToken.Id, Guid.Parse(tokenDto.UserId), RevokedState);
//            }

//            var dbTokens = _mapper.Map<RefreshTokenDto, TbRefreshToken>(tokenDto);
//            await _repository.Add(dbTokens);
//            return true;
//        }

//        /// <summary>Issues a new refresh token for a user and revokes the user's other active tokens.</summary>
//        public async Task<RefreshTokenDto> IssueRefreshTokenAsync(string userId, string createdBy = null, int daysValid = 0)
//        {
//            if (string.IsNullOrEmpty(userId)) throw new ArgumentNullException(nameof(userId));

//            daysValid = ResolveDaysValid(daysValid);

//            var existing = await _repository.GetList(r => r.UserId == userId && r.CurrentState == ActiveState);
//            foreach (var tok in existing)
//            {
//                await _repository.ChangeStatus(tok.Id, Guid.Parse(userId), RevokedState);
//            }

//            var dbToken = _mapper.Map<RefreshTokenDto, TbRefreshToken>(NewTokenDto(userId, daysValid));
//            await _repository.Add(dbToken);
//            return _mapper.Map<TbRefreshToken, RefreshTokenDto>(dbToken);
//        }


//        /// <summary>Validates an incoming refresh token and rotates it (revoke old, issue new).</summary>
//        public async Task<RefreshTokenDto> RotateRefreshTokenAsync(string userId, string incomingRefreshToken, string createdBy = null, int daysValid = 0)
//        {
//            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(incomingRefreshToken))
//                return null;

//            daysValid = ResolveDaysValid(daysValid);

//            var matches = await _repository.GetList(r => r.UserId == userId && r.Token == incomingRefreshToken && r.CurrentState == ActiveState);
//            var match = matches?.FirstOrDefault();
//            if (match == null)
//            {
//                // token invalid or already revoked
//                return null;
//            }

//            await _repository.ChangeStatus(match.Id, Guid.Parse(userId), RevokedState);
//            return await IssueRefreshTokenAsync(userId, createdBy, daysValid);
//        }



//        /// <summary>Revokes every active token of a user (security incident, logout, password reset).</summary>
//        public async Task RevokeAllUserTokensAsync(string userId, string reason = "Security alert")
//        {
//            if (string.IsNullOrEmpty(userId))
//                return;

//            var activeTokens = await _repository.GetList(r => r.UserId == userId && r.CurrentState == ActiveState);
//            foreach (var token in activeTokens)
//            {
//                await _repository.UpdateFields(token.Id, t =>
//                {
//                    t.CurrentState = RevokedState;
//                    t.RevokedAt = DateTime.UtcNow;
//                    t.RevokedReason = reason;
//                });
//            }
//        }

//        /// <summary>
//        /// Rotation used by the refresh endpoint. The old token is marked revoked with reason
//        /// RefreshTokenReasons.Rotated, which is how a later reuse of it is recognised as theft.
//        /// </summary>
//        public async Task<RefreshTokenDto> RotateRefreshTokenWithTrackingAsync(
//            string userId,
//            string incomingRefreshToken,
//            int daysValid = 0)
//        {
//            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(incomingRefreshToken))
//                return null;

//            daysValid = ResolveDaysValid(daysValid);

//            var matches = await _repository.GetList(r =>
//                r.UserId == userId &&
//                r.Token == incomingRefreshToken &&
//                r.CurrentState == ActiveState);
//            var match = matches?.FirstOrDefault();
//            if (match == null)
//            {
//                // Token invalid or already revoked
//                return null;
//            }

//            await _repository.UpdateFields(match.Id, token =>
//            {
//                token.CurrentState = RevokedState;
//                token.RevokedAt = DateTime.UtcNow;
//                token.RevokedReason = RefreshTokenReasons.Rotated;
//            });

//            var dbToken = _mapper.Map<RefreshTokenDto, TbRefreshToken>(NewTokenDto(userId, daysValid));
//            await _repository.Add(dbToken);
//            return _mapper.Map<TbRefreshToken, RefreshTokenDto>(dbToken);
//        }
//    }
//}


















