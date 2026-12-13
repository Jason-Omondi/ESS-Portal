
namespace NexusEcom.Data.DataTransferObjects
{
    public class UserDto
    {
        // Only EmployeeNumber is always required. The others are nullable so [ApiController]
        // doesn't demand them on every request (e.g. Login sends only EmployeeNumber + Password).
        public string? Email { get; set; }
        public string EmployeeNumber { get; set; } = string.Empty;

        public string? Password { get; set; }
        public string? FullName { get; set; }
        public string? PhoneNumber { get; set; }
        public string? Role { get; set; }

        // Required by Register: the one-time code an Admin/HR issued for this employee.
        public string? ActivationCode { get; set; }
    }

    /// <summary>Admin/HR: add an employee (they then activate the account with a one-time code).</summary>
    public class CreateEmployeeDto
    {
        public string EmployeeNumber { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public string Role { get; set; } = "Employee";
        public int AnnualLeaveDays { get; set; } = 21;
    }

    public enum LoginOutcome { Success, InvalidCredentials, LockedOut }
}
