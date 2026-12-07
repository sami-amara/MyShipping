namespace Business.DTOS
{
    public class DeactivatedUserDto
    {
        public string Id { get; set; } = "";
        public string Email { get; set; } = "";
        public string FirstName { get; set; } = "";
        public string LastName { get; set; } = "";
        public DateTime? DeactivatedAt { get; set; }
    }
}








