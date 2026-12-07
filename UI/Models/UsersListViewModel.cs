// UI/Models/UsersListViewModel.cs
using Business.DTOS;
using DataAccessLayer.Model;

namespace UI.Models
{
    public class UsersListViewModel
    {
        public PagedResult<UserListItemDto> Paged { get; set; } = new();
        public PaginationInfo Pager { get; set; } = new();
        public string? Search { get; set; }
    }
}