using System.Net.Mail;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging;
using NexusEcom.Controllers.Services.Interfaces;
using NexusEcom.Data.DataTransferObjects;
using NexusEcom.Utils;

namespace NexusEcom.Controllers.Endpoints
{
    [ApiController]
    [Route("DataTransfer")]
    [Authorize] // everything requires a valid token unless explicitly marked [AllowAnonymous]
    public partial class AuthController : ControllerBase
    {
        private const string ManagerRoles = DefaultConfigs.ROLE_ADMIN + "," + DefaultConfigs.ROLE_HR;

        private readonly IUserService _userService;
        private readonly ILeaveService _leaveService;
        private readonly ILogger<AuthController> _logger;

        public AuthController(IUserService userService, ILeaveService leaveService, ILogger<AuthController> logger)
        {
            _userService = userService;
            _leaveService = leaveService;
            _logger = logger;
        }

        private string? CurrentEmployeeNumber => User.FindFirst(DefaultConfigs.CLAIM_EMPLOYEE_NUMBER)?.Value;

        private static DefaultConfigs.DefaultResponse Fail(string message, int status = 0) =>
            new(status == 0 ? DefaultConfigs.STATUS_FAIL : status, message, null!, null!, false);

        // BCrypt only reads the first 72 bytes, so longer passwords would be silently truncated.
        private static string? PasswordProblem(string? password) =>
            string.IsNullOrEmpty(password) || password.Length < 10 ? "Password must be at least 10 characters."
            : Encoding.UTF8.GetByteCount(password) > 72 ? "Password must be at most 72 bytes."
            : null;

        [GeneratedRegex("^[A-Z0-9-]{2,20}$")]
        private static partial Regex EmployeeNumberPattern();

        [GeneratedRegex(@"^\+?[0-9 ]{7,20}$")]
        private static partial Regex PhonePattern();

        /// <summary>
        /// Activates a pre-provisioned employee account. Requires the employee number AND the one-time
        /// activation code issued by Admin/HR (see IssueActivationCode).
        /// </summary>
        [HttpPost("Register")]
        [AllowAnonymous]
        [EnableRateLimiting(DefaultConfigs.AUTH_RATE_LIMIT_POLICY)]
        public async Task<IActionResult> Register(UserDto request)
        {
            if (string.IsNullOrWhiteSpace(request.EmployeeNumber) || string.IsNullOrWhiteSpace(request.ActivationCode))
                return BadRequest(Fail("Employee number, activation code and password are required.", DefaultConfigs.STATUS_ERROR));

            if (PasswordProblem(request.Password) is { } problem)
                return BadRequest(Fail(problem, DefaultConfigs.STATUS_ERROR));

            if (!await _userService.RegisterUserAsync(request))
            {
                // One generic message for unknown employee / already registered / bad or expired code,
                // so the endpoint can't be used to discover which employee numbers exist.
                return BadRequest(Fail("Registration failed. Check your employee number and activation code."));
            }

            return Ok(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_SUCCESS, "User registered successfully!", "", "", true));
        }

        [HttpPost("Login")]
        [AllowAnonymous]
        [EnableRateLimiting(DefaultConfigs.AUTH_RATE_LIMIT_POLICY)]
        public async Task<IActionResult> Login(UserDto request)
        {
            if (string.IsNullOrEmpty(request.EmployeeNumber) || string.IsNullOrEmpty(request.Password))
                return BadRequest(Fail(DefaultConfigs.ERROR_MESSAGE, DefaultConfigs.STATUS_ERROR));

            var outcome = await _userService.ValidateUserLoginAsync(request.EmployeeNumber, request.Password);
            if (outcome != LoginOutcome.Success)
            {
                if (outcome == LoginOutcome.LockedOut)
                    _logger.LogWarning("Login attempt on locked account {EmployeeNumber}", request.EmployeeNumber);

                // Same answer for wrong password, unknown employee and locked account.
                return Unauthorized(Fail("Invalid employee number or password, or the account is temporarily locked."));
            }

            var userData = await _userService.GetByEmpNoAsync(request.EmployeeNumber);
            var token = DefaultConfigs.GenerateToken(userData!.Email!, userData.EmployeeNumber, userData.Role!);

            // Not every account has a leave balance (e.g. the bootstrap admin); that must not block login.
            LeaveBalanceDto? leaveBalance = null;
            try { leaveBalance = await _leaveService.GetLeaveBalanceAsync(userData.EmployeeNumber); }
            catch (KeyNotFoundException) { }
            var leaveApplications = await _leaveService.GetLeaveRequestsByEmployeeIdAsync(userData.EmployeeNumber);

            var finalData = new
            {
                userData = new { userData.Email, userData.EmployeeNumber, userData.FullName, userData.PhoneNumber, userData.Role },
                leaveBalance,
                leaveAppliations = leaveApplications, // field name kept for existing clients
            };

            return Ok(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_SUCCESS, "Request processed successfully!", token, finalData, true));
        }

        public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

        /// <summary>Changes the caller's password and signs out every other session.</summary>
        [HttpPost("ChangePassword")]
        [EnableRateLimiting(DefaultConfigs.AUTH_RATE_LIMIT_POLICY)]
        public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
        {
            if (PasswordProblem(request.NewPassword) is { } problem)
                return BadRequest(Fail(problem, DefaultConfigs.STATUS_ERROR));

            if (!await _userService.ChangePasswordAsync(CurrentEmployeeNumber!, request.CurrentPassword, request.NewPassword))
                return BadRequest(Fail("Current password is incorrect, or the account is temporarily locked."));

            _logger.LogInformation("Password changed for {EmployeeNumber}", CurrentEmployeeNumber);
            return Ok(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_SUCCESS, "Password changed. Please log in again.", null!, null!, true));
        }

        /// <summary>
        /// Admin/HR: add an employee and their annual-leave balance. HR can only add Employees;
        /// only an Admin can create HR or Admin accounts.
        /// </summary>
        [HttpPost("CreateEmployee")]
        [Authorize(Roles = ManagerRoles)]
        public async Task<IActionResult> CreateEmployee(CreateEmployeeDto request)
        {
            request.EmployeeNumber = request.EmployeeNumber?.Trim().ToUpperInvariant() ?? string.Empty;

            string? problem =
                !EmployeeNumberPattern().IsMatch(request.EmployeeNumber) ? "Employee number must be 2-20 letters, digits or dashes."
                : string.IsNullOrWhiteSpace(request.FullName) || request.FullName.Length > 100 ? "Full name is required (max 100 characters)."
                : !MailAddress.TryCreate(request.Email, out _) || request.Email.Length > 255 ? "A valid email address is required."
                : !PhonePattern().IsMatch(request.PhoneNumber ?? string.Empty) ? "A valid phone number is required."
                : !DefaultConfigs.VALID_ROLES.Contains(request.Role) ? $"Role must be one of: {string.Join(", ", DefaultConfigs.VALID_ROLES)}."
                : request.AnnualLeaveDays is < 0 or > 60 ? "Annual leave days must be between 0 and 60."
                : null;
            if (problem != null) return BadRequest(Fail(problem, DefaultConfigs.STATUS_ERROR));

            if (request.Role != DefaultConfigs.ROLE_EMPLOYEE && !User.IsInRole(DefaultConfigs.ROLE_ADMIN))
                return StatusCode(403, Fail("Only an Admin can create HR or Admin accounts."));

            if (!await _userService.CreateEmployeeAsync(request))
                return Conflict(Fail("An employee with that number or email already exists."));

            _logger.LogInformation("Employee {EmployeeNumber} ({Role}) created by {Creator}", request.EmployeeNumber, request.Role, CurrentEmployeeNumber);
            return Ok(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_SUCCESS,
                "Employee created. Issue an activation code so they can set a password.", null!,
                new { request.EmployeeNumber, request.FullName, request.Email, request.Role }, true));
        }

        /// <summary>
        /// Admin/HR: issue a one-time activation code (valid 72h) for an employee who has not registered yet.
        /// The code is returned once - hand it to the employee through a trusted channel.
        /// </summary>
        [HttpPost("IssueActivationCode/{employeeNumber}")]
        [Authorize(Roles = ManagerRoles)]
        public async Task<IActionResult> IssueActivationCode(string employeeNumber)
        {
            var code = await _userService.IssueActivationCodeAsync(employeeNumber);
            if (code == null)
                return BadRequest(Fail("Employee not found or already registered."));

            _logger.LogInformation("Activation code issued for {EmployeeNumber} by {Issuer}", employeeNumber, CurrentEmployeeNumber);
            return Ok(new DefaultConfigs.DefaultResponse(
                DefaultConfigs.STATUS_SUCCESS, "Activation code issued (valid for 72 hours).", null!,
                new { employeeNumber, activationCode = code }, true));
        }

        [HttpGet("GetAllUsers")]
        [Authorize(Roles = ManagerRoles)]
        public async Task<IActionResult> GetAllUsers(int pageNumber = 1, int pageSize = 10)
        {
            pageNumber = Math.Max(1, pageNumber);
            pageSize = Math.Clamp(pageSize, 1, 100);
            var users = await _userService.GetAllUsersAsync(pageNumber, pageSize);

            if (users.Count == 0)
                return NotFound(Fail("No users found.", DefaultConfigs.STATUS_ERROR));

            return Ok(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_SUCCESS, "Users retrieved successfully!", "", users, true));
        }

        [HttpPut("UpdateUser")]
        [Authorize(Roles = DefaultConfigs.ROLE_ADMIN)]
        public async Task<IActionResult> UpdateUser([FromBody] UserDto request)
        {
            if (string.IsNullOrWhiteSpace(request.EmployeeNumber))
                return BadRequest(Fail("Employee number is required.", DefaultConfigs.STATUS_ERROR));

            if (!string.IsNullOrWhiteSpace(request.Role) && !DefaultConfigs.VALID_ROLES.Contains(request.Role))
                return BadRequest(Fail($"Role must be one of: {string.Join(", ", DefaultConfigs.VALID_ROLES)}.", DefaultConfigs.STATUS_ERROR));

            if (!string.IsNullOrWhiteSpace(request.Email) && !MailAddress.TryCreate(request.Email, out _))
                return BadRequest(Fail("A valid email address is required.", DefaultConfigs.STATUS_ERROR));

            if (!await _userService.UpdateUserAsync(request))
                return NotFound(Fail("User not found, or the email is already in use."));

            var data = await _userService.GetByEmpNoAsync(request.EmployeeNumber);
            _logger.LogInformation("User {EmployeeNumber} updated by {Admin}", request.EmployeeNumber, CurrentEmployeeNumber);

            return Ok(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_SUCCESS, "User updated successfully!", null!,
                data == null ? null! : new { data.Email, data.EmployeeNumber, data.FullName, data.PhoneNumber, data.Role }, true));
        }

        [HttpDelete("DeleteUser/{employeeId}")]
        [Authorize(Roles = DefaultConfigs.ROLE_ADMIN)]
        public async Task<IActionResult> DeleteUser(string employeeId)
        {
            if (string.Equals(employeeId, CurrentEmployeeNumber, StringComparison.OrdinalIgnoreCase))
                return BadRequest(Fail("You cannot delete your own account.", DefaultConfigs.STATUS_ERROR));

            if (!await _userService.DeleteUserAsync(employeeId))
                return NotFound(Fail("User not found."));

            _logger.LogInformation("User {EmployeeNumber} deleted by {Admin}", employeeId, CurrentEmployeeNumber);
            return Ok(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_SUCCESS, "User deleted successfully!", null!, null!, true));
        }
    }
}
