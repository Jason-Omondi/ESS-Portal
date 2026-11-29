
namespace NexusEcom.Data.Entities
{
    public class User
    {
        public int UserId { get; set; }
        public string Email { get; set; }
        public string EmployeeNumber { get; set; }
        public string FullName { get; set; }
        public string PhoneNumber { get; set; }
        public string PasswordHash { get; set; }
        public string Role { get; set; } // e.g., "Admin", "Employee", "HR"
        public DateTime CreatedAt { get; set; }
        public DateTime? LastLogin { get; set; }

        // One-time account activation code (BCrypt hash) issued by Admin/HR; cleared on use.
        public string? ActivationCodeHash { get; set; }
        public DateTime? ActivationCodeExpiresAt { get; set; }
    }
}

