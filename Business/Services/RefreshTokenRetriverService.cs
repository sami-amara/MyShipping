using AutoMapper;
using Business.Contracts;
using Business.DTOS;
using DataAccessLayer.Contracts;
using Domains;
using System;
using System.Threading.Tasks;

namespace Business.Services
{
    public class RefreshTokenRetriverService : IRefreshTokenRetriver
    {
        private readonly IGenericRepository<TbRefreshToken> _repository;
        private readonly IMapper _mapper;

        public RefreshTokenRetriverService(IGenericRepository<TbRefreshToken> repository, IMapper mapper)
        {
            _mapper = mapper;
            _repository = repository;
        }
        public async Task<RefreshTokenDto?> GetByToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
                return null;

            var hash = RefreshTokenHasher.Hash(token);
            var refreshToken = await _repository.GetFirstOrDefault(r => r.TokenHash == hash);

            return refreshToken == null
                ? null
                : _mapper.Map<TbRefreshToken, RefreshTokenDto>(refreshToken);
        }
        //public async Task<RefreshTokenDto?> GetByToken(string token)
        //{
        //    var refreshToken = await Task.Run(() => _repository.GetFirstOrDefault(r => r.Token == token));
        //    return refreshToken == null
        //        ? null
        //        : _mapper.Map<TbRefreshToken, RefreshTokenDto>(refreshToken);
        //}
    }
}
