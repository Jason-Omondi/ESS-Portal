using NexusEcom.Data.DataTransferObjects;
using NexusEcom.Data.Entities;

namespace NexusEcom.Data.Repositories.Interfaces
{
    public interface IUserRepository
    {
        Task<User?> GetByEmailAsync(string email);
        Task<User?> GetByEmpNoAsync(string employeeNo);
        Task<List<UserDto>> GetAllUsersAsync(int pageNumber, int pageSize);

        Task<bool> UpdateUserAsync(UserDto updatedUser);
        Task<bool> DeleteUserAsync(string employeeId);

        /// <summary>Creates the employee and their annual-leave balance. False if the number or email is taken.</summary>
        Task<bool> CreateEmployeeAsync(CreateEmployeeDto employee);

        Task<bool> RegisterUserIfUserExists(string employeeNo, string activationCode, string password);
        Task<string?> IssueActivationCodeAsync(string employeeNo, TimeSpan validFor);

        /// <summary>Creates the built-in admin if missing and gives it a password only if it has none.</summary>
        Task EnsureBootstrapAdminAsync(string employeeNo, string email, string password);

        Task<LoginOutcome> ValidateUserPasswordAsync(string employeeNo, string password);

        /// <summary>Requires the current password; afterwards every previously issued token is revoked.</summary>
        Task<bool> ChangePasswordAsync(string employeeNo, string currentPassword, string newPassword);

        /// <summary>Token check on every request: the user still exists, has this role, and the token is not revoked.</summary>
        Task<bool> IsTokenStillValidAsync(string employeeNo, string role, DateTime issuedAtUtc);
    }
}
