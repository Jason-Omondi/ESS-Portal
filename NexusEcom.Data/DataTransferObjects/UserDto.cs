
namespace NexusEcom.Data.DataTransferObjects
{
    public class UserDto
    {
        //public int UserId { get; set; }
        // Only EmployeeNumber is always required. The others are nullable so [ApiController]
        // doesn't demand them on every request (e.g. Login sends only EmployeeNumber + Password).
        public string? Email { get; set; }
        public string EmployeeNumber { get; set; }

        public string? Password {  get; set; }
        public string? FullName { get; set; }
        public string? PhoneNumber { get; set; }
        public string? Role { get; set; }

        // Required by Register: the one-time code an Admin/HR issued for this employee.
        public string? ActivationCode { get; set; }
    }
}
