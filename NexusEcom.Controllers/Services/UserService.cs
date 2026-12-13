using AutoMapper;
using NexusEcom.Controllers.Services.Interfaces;
using NexusEcom.Data.DataTransferObjects;
using NexusEcom.Data.Repositories.Interfaces;

namespace NexusEcom.Controllers.Services
{
    public class UserService : IUserService
    {
        // Activation codes are valid for 72 hours.
        private static readonly TimeSpan ActivationCodeLifetime = TimeSpan.FromHours(72);

        private readonly IUserRepository _userRepository;
        private readonly IMapper _mapper;

        public UserService(IUserRepository userRepository, IMapper mapper)
        {
            _userRepository = userRepository;
            _mapper = mapper;
        }

        public Task<bool> RegisterUserAsync(UserDto userDto) =>
            _userRepository.RegisterUserIfUserExists(userDto.EmployeeNumber, userDto.ActivationCode ?? string.Empty, userDto.Password ?? string.Empty);

        public Task<bool> CreateEmployeeAsync(CreateEmployeeDto employee) =>
            _userRepository.CreateEmployeeAsync(employee);

        public Task<string?> IssueActivationCodeAsync(string employeeNo) =>
            _userRepository.IssueActivationCodeAsync(employeeNo, ActivationCodeLifetime);

        public Task<LoginOutcome> ValidateUserLoginAsync(string employeeNo, string password) =>
            _userRepository.ValidateUserPasswordAsync(employeeNo, password);

        public Task<bool> ChangePasswordAsync(string employeeNo, string currentPassword, string newPassword) =>
            _userRepository.ChangePasswordAsync(employeeNo, currentPassword, newPassword);

        public Task<bool> UpdateUserAsync(UserDto updatedUser) =>
            _userRepository.UpdateUserAsync(updatedUser);

        public Task<bool> DeleteUserAsync(string employeeNumber) =>
            _userRepository.DeleteUserAsync(employeeNumber);

        public Task<List<UserDto>> GetAllUsersAsync(int pageNumber = 1, int pageSize = 10) =>
            _userRepository.GetAllUsersAsync(pageNumber, pageSize);

        public async Task<UserDto?> GetByEmpNoAsync(string empNo)
        {
            var user = await _userRepository.GetByEmpNoAsync(empNo);
            return user == null ? null : _mapper.Map<UserDto>(user);
        }
    }
}
