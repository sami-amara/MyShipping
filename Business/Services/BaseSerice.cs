
using AutoMapper;
using Business.Contracts;
using DataAccessLayer.Contracts;
using Domains;

namespace Business.Services
{
    /// <summary>
    /// Generic CRUD service. It stamps CreatedBy / UpdatedBy with the current user,
    /// so the only thing it needs to know about users is "who is logged in?" (ICurrentUser).
    /// </summary>
    public class BaseService<T, DTO> : IBaseService<T, DTO> where T : BaseTable
    {
        private readonly IGenericRepository<T> _repository;
        private readonly IMapper _mapper;
        private readonly ICurrentUser _currentUser;

        public BaseService(IGenericRepository<T> repository, IMapper mapper, ICurrentUser currentUser)
        {
            _repository = repository;
            _mapper = mapper;
            _currentUser = currentUser;
        }
      
        public BaseService(IUnitOfWork unitOfWork, IMapper mapper, ICurrentUser currentUser)
        {
            _repository = unitOfWork.Repository<T>();
            _mapper = mapper;
            _currentUser = currentUser;
        }
      
        public async Task<List<DTO>> GetAll()
        {
            var list = await _repository.GetAll().ConfigureAwait(false);
            return _mapper.Map<List<T>, List<DTO>>(list);
        }
   
        public async Task<(bool Success, Guid Id)> Add(DTO entity)
        {
            var dbObject = _mapper.Map<DTO, T>(entity);
            dbObject.CreatedBy = _currentUser.GetLoggedInUser();
            dbObject.CreatedDate = DateTime.UtcNow;
            dbObject.CurrentState = (int)Domains.EntityState.Active;

            var (success, id) = await _repository.Add(dbObject).ConfigureAwait(false);
            return (success, id);
        }
        public async Task<DTO> GetById(Guid id)
        {
            var entity = await _repository.GetById(id).ConfigureAwait(false);

            // Not found: pass null up so the caller can answer 404 / NotFound().
            return entity == null ? default! : _mapper.Map<T, DTO>(entity);
        }
        //public async Task<DTO> GetById(Guid id)
        //{
        //    var entity = await _repository.GetById(id).ConfigureAwait(false);
        //    return _mapper.Map<T, DTO>(entity);
        //}

        public async Task<bool> UpdateAsync(DTO entity)
        {
            var objectToUpdate = _mapper.Map<DTO, T>(entity);
            objectToUpdate.UpdatedDate = DateTime.UtcNow;
            objectToUpdate.UpdatedBy = _currentUser.GetLoggedInUser();
            return await _repository.Update(objectToUpdate).ConfigureAwait(false);
        }

        public async Task<bool> ChangeStatus(Guid id, int status = (int)Domains.EntityState.Active)
        {
            return await _repository.ChangeStatus(id, _currentUser.GetLoggedInUser(), status).ConfigureAwait(false);
        }

        public async Task<bool> Delete(Guid id)
        {
            return await _repository.Delete(id, _currentUser.GetLoggedInUser()).ConfigureAwait(false);
        }
    }
}











