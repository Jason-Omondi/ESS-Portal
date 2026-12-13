
namespace NexusEcom.Data.Entities
{
    public class User
    {
        public int UserId { get; set; }
        public string Email { get; set; } = string.Empty;
        public string EmployeeNumber { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public string? PasswordHash { get; set; }
        public string Role { get; set; } = string.Empty; // "Admin", "HR" or "Employee"
        public DateTime CreatedAt { get; set; }
        public DateTime? LastLogin { get; set; }

        // One-time account activation code (BCrypt hash) issued by Admin/HR; cleared on use.
        public string? ActivationCodeHash { get; set; }
        public DateTime? ActivationCodeExpiresAt { get; set; }

        // Account lockout: after too many wrong passwords the account is locked for a while,
        // which stops password guessing even when it is spread across many IP addresses.
        public int FailedLoginCount { get; set; }
        public DateTime? LockoutEndsAt { get; set; }

        // Tokens issued before this moment are rejected (set when the role changes or the password is set),
        // so a demoted or removed user cannot keep using an old token until it expires.
        public DateTime TokensValidAfter { get; set; }
    }
}
