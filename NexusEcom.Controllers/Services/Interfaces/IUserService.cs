using NexusEcom.Data.DataTransferObjects;

namespace NexusEcom.Controllers.Services.Interfaces
{
    public interface IUserService
    {
        Task<bool> RegisterUserAsync(UserDto userDto);
        Task<bool> CreateEmployeeAsync(CreateEmployeeDto employee);
        Task<string?> IssueActivationCodeAsync(string employeeNo);
        Task<LoginOutcome> ValidateUserLoginAsync(string employeeNo, string password);
        Task<bool> ChangePasswordAsync(string employeeNo, string currentPassword, string newPassword);
        Task<bool> UpdateUserAsync(UserDto updatedUser);
        Task<bool> DeleteUserAsync(string employeeNumber);
        Task<List<UserDto>> GetAllUsersAsync(int pageNumber = 1, int pageSize = 10);
        Task<UserDto?> GetByEmpNoAsync(string empNo);
    }
}
