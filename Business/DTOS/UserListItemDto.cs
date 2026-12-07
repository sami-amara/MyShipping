// Business/DTOS/UserListItemDto.cs
// A read-only row for the admin users list. Separate from UserDto so the edit form
// can never bind (and be over-posted with) list-only fields like IsDeactivated.
namespace Business.DTOS
{
    public class UserListItemDto
    {
        public string Id { get; set; } = string.Empty;
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Phone { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public bool IsLockedOut { get; set; }
        public bool IsDeactivated { get; set; }
    }
}