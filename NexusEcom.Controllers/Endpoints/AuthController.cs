using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging;
using NexusEcom.Controllers.Services;
using NexusEcom.Controllers.Services.Interfaces;
using NexusEcom.Data.DataTransferObjects;
using NexusEcom.Utils;

namespace NexusEcom.Controllers.Endpoints
{

    [ApiController]
    [Route("DataTransfer")]
    [Authorize] // everything requires a valid token unless explicitly marked [AllowAnonymous]
    public class AuthController : ControllerBase
    {
        private readonly UserService _authService;
        private readonly IUserService _userService;
        private readonly ILeaveService _leaveService;
        private readonly ILogger<AuthController> _logger;

        public AuthController(UserService authService, IUserService userService, ILeaveService leaveService, ILogger<AuthController> logger)
        {
            this._authService = authService;
            this._userService = userService;
            this._leaveService = leaveService;
            this._logger = logger;
        }


        /// <summary>
        /// Activates a pre-provisioned employee account. Requires the employee number AND the one-time
        /// activation code issued by Admin/HR (see IssueActivationCode), so knowing an employee number
        /// is no longer enough to take over an account.
        /// </summary>
        [HttpPost("Register")]
        [AllowAnonymous]
        [EnableRateLimiting(DefaultConfigs.AUTH_RATE_LIMIT_POLICY)]
        public async Task<IActionResult> Register(UserDto request)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(request.EmployeeNumber) || string.IsNullOrWhiteSpace(request.Password)
                    || string.IsNullOrWhiteSpace(request.ActivationCode))
                {
                    return BadRequest(new DefaultConfigs.DefaultResponse(
                        DefaultConfigs.STATUS_ERROR,
                        "Invalid request! Employee number, activation code and password are required.",
                        null,
                        null,
                        false
                    ));
                }

                if (request.Password.Length < 8)
                {
                    return BadRequest(new DefaultConfigs.DefaultResponse(
                        DefaultConfigs.STATUS_ERROR, "Password must be at least 8 characters.", null, null, false));
                }

                var result = await _authService.RegisterUserAsync(request);

                if (!result)
                {
                    // One generic message for unknown employee / already registered / bad or expired code,
                    // so the endpoint can't be used to discover which employee numbers exist.
                    return BadRequest(new DefaultConfigs.DefaultResponse(
                        DefaultConfigs.STATUS_FAIL,
                        "Registration failed. Check your employee number and activation code.",
                        null,
                        null,
                        false
                    ));
                }

                return Ok(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_SUCCESS,
                    "User registered successfully!",
                    "",
                    "",
                    true
                ));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Registration failed");
                return StatusCode(500, new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL, DefaultConfigs.ERROR_MESSAGE, null, null, false));
            }
        }


        [HttpPost("Login")]
        [AllowAnonymous]
        [EnableRateLimiting(DefaultConfigs.AUTH_RATE_LIMIT_POLICY)]
        public  async Task<IActionResult> Login(UserDto request)
        {
            var employeeNo = request.EmployeeNumber;
            var password = request.Password;

            try
            {
                if (string.IsNullOrEmpty(employeeNo) || string.IsNullOrEmpty(password))
                {
                    return BadRequest(new DefaultConfigs.DefaultResponse(
                        DefaultConfigs.STATUS_ERROR,
                        DefaultConfigs.ERROR_MESSAGE,
                        null,
                        null,
                        false
                        ));
                }

                if (!await _authService.ValidateUserLoginAsync(employeeNo, password))
                {
                    return Unauthorized(new DefaultConfigs.DefaultResponse(
                        DefaultConfigs.STATUS_ERROR,
                        "Invalid employee number or password.",
                        null,
                        null,
                        false
                        ));
                }

                var userData = await _authService.GetByEmpNoAsync(employeeNo);
                // Token carries identity + the user's real role. The password is never placed in a token.
                var token = DefaultConfigs.GenerateToken(userData!.Email, userData.EmployeeNumber, userData.Role);
                // Not every account has a leave balance (e.g. the seeded admin EMP000); that must not block login.
                LeaveBalanceDto? leaveBalance = null;
                try { leaveBalance = await _leaveService.GetLeaveBalanceAsync(employeeNo); }
                catch (KeyNotFoundException) { }
                var leaveAppliations = await _leaveService.GetLeaveRequestsByEmployeeIdAsync(employeeNo);
                var finalData = new
                {
                    userData = new { userData.Email, userData.EmployeeNumber, userData.FullName, userData.PhoneNumber, userData.Role },
                    leaveBalance,
                    leaveAppliations,
                };

                return Ok(
            new DefaultConfigs.DefaultResponse(
                DefaultConfigs.STATUS_SUCCESS,
                "Request processed successfully!",
                token,
                finalData!,
                true
                )
            );

            }
            catch (Exception e)
            {
                _logger.LogError(e, "Login failed");
               return StatusCode(500, new DefaultConfigs.DefaultResponse(
                   DefaultConfigs.STATUS_FAIL,
                   DefaultConfigs.ERROR_MESSAGE,
                   null,
                   null,
                   false
               ));
            }
        }

        /// <summary>
        /// Admin/HR: issue a one-time activation code (valid 72h) for an employee who has not registered yet.
        /// The code is returned once - hand it to the employee through a trusted channel.
        /// </summary>
        [HttpPost("IssueActivationCode/{employeeNumber}")]
        [Authorize(Roles = DefaultConfigs.ROLE_ADMIN + "," + DefaultConfigs.ROLE_HR)]
        public async Task<IActionResult> IssueActivationCode(string employeeNumber)
        {
            try
            {
                var code = await _userService.IssueActivationCodeAsync(employeeNumber);
                if (code == null)
                {
                    return BadRequest(new DefaultConfigs.DefaultResponse(
                        DefaultConfigs.STATUS_FAIL, "Employee not found or already registered.", null, null, false));
                }

                _logger.LogInformation("Activation code issued for {EmployeeNumber} by {Issuer}", employeeNumber, User.Identity?.Name);
                return Ok(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_SUCCESS, "Activation code issued (valid for 72 hours).", null,
                    new { employeeNumber, activationCode = code }, true));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Issuing activation code failed");
                return StatusCode(500, new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL, DefaultConfigs.ERROR_MESSAGE, null, null, false));
            }
        }

        [HttpGet("GetAllUsers")]
        [Authorize(Roles = DefaultConfigs.ROLE_ADMIN + "," + DefaultConfigs.ROLE_HR)]
        public async Task<IActionResult> GetAllUsers(int pageNumber = 1, int pageSize = 10)
        {
            try
            {
                pageNumber = Math.Max(1, pageNumber);
                pageSize = Math.Clamp(pageSize, 1, 100);
                var users = await _userService.GetAllUsersAsync(pageNumber, pageSize);

                if (users == null || !users.Any())
                {
                    return NotFound(new DefaultConfigs.DefaultResponse(
                        DefaultConfigs.STATUS_ERROR,
                        "No users found.",
                        null,
                        null,
                        false
                    ));
                }

                return Ok(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_SUCCESS,
                    "Users retrieved successfully!",
                    "",
                    users,
                    true
                ));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "GetAllUsers failed");
                return StatusCode(500, new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL, DefaultConfigs.ERROR_MESSAGE, null, null, false));
            }
        }

        // Update User (Protected)
        [HttpPut("UpdateUser")]
        [Authorize(Roles = DefaultConfigs.ROLE_ADMIN)]
        public async Task<IActionResult> UpdateUser([FromBody] UserDto request)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(request.EmployeeNumber))
                {
                    return BadRequest(new DefaultConfigs.DefaultResponse(
                        DefaultConfigs.STATUS_ERROR, "Employee number is required.", null, null, false));
                }

                if (!string.IsNullOrWhiteSpace(request.Role) && !DefaultConfigs.VALID_ROLES.Contains(request.Role))
                {
                    return BadRequest(new DefaultConfigs.DefaultResponse(
                        DefaultConfigs.STATUS_ERROR, $"Role must be one of: {string.Join(", ", DefaultConfigs.VALID_ROLES)}.", null, null, false));
                }

                var result = await _userService.UpdateUserAsync(request.EmployeeNumber, request);

                if (!result)
                {
                    return StatusCode(500, new DefaultConfigs.DefaultResponse(
                        DefaultConfigs.STATUS_FAIL,
                        "Failed to update user.",
                        null,
                        null,
                        false
                    ));
                }

                var data = await _authService.GetByEmpNoAsync(request.EmployeeNumber);
                _logger.LogInformation("User {EmployeeNumber} updated by {Admin}", request.EmployeeNumber, User.Identity?.Name);

                return Ok(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_SUCCESS,
                    "User updated successfully!",
                    null,
                    data == null ? null : new { data.Email, data.EmployeeNumber, data.FullName, data.PhoneNumber, data.Role },
                    true
                ));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "UpdateUser failed");
                return StatusCode(500, new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL, DefaultConfigs.ERROR_MESSAGE, null, null, false));
            }
        }

        // Delete User (Protected)
        [HttpDelete("DeleteUser/{employeeId}")]
        [Authorize(Roles = DefaultConfigs.ROLE_ADMIN)]
        public async Task<IActionResult> DeleteUser(string employeeId)
        {
            try
            {
                if (string.Equals(employeeId, User.FindFirst(DefaultConfigs.CLAIM_EMPLOYEE_NUMBER)?.Value, StringComparison.OrdinalIgnoreCase))
                {
                    return BadRequest(new DefaultConfigs.DefaultResponse(
                        DefaultConfigs.STATUS_ERROR, "You cannot delete your own account.", null, null, false));
                }

                var result = await _userService.DeleteUserAsync(employeeId);

                if (!result)
                {
                    return StatusCode(500, new DefaultConfigs.DefaultResponse(
                        DefaultConfigs.STATUS_FAIL,
                        "Failed to delete user.",
                        null,
                        null,
                        false
                    ));
                }

                _logger.LogInformation("User {EmployeeNumber} deleted by {Admin}", employeeId, User.Identity?.Name);
                return Ok(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_SUCCESS,
                    "User deleted successfully!",
                    null,
                    null,
                    true
                ));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "DeleteUser failed");
                return StatusCode(500, new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL, DefaultConfigs.ERROR_MESSAGE, null, null, false));
            }
        }

    }
}


/*
[HttpPost]
[Route("Login")]
[AllowAnonymous]
public async Task<IActionResult> Login(UserDto request)
{

    var employeeNo = request.EmployeeNumber;
    var password = request.Password;
    try
    {
        if (employeeNo == null)
        {
            Console.WriteLine($"bad request");
            return BadRequest(new DefaultConfigs.DefaultResponse(
                DefaultConfigs.STATUS_ERROR,
                DefaultConfigs.ERROR_MESSAGE,
                null,
                null,
                false
                ));
        }

        if (!await _authService.ValidateUserLoginAsync(employeeNo, password))
        {
            Console.WriteLine($"Failed to validate login user: {employeeNo}");
            return BadRequest(new DefaultConfigs.DefaultResponse(
                DefaultConfigs.STATUS_FAIL,
                DefaultConfigs.ERROR_MESSAGE,
                null,
                null,
                false
                ));
        }
        var data = _authService.GetByEmpNoAsync(employeeNo); //returns all user information
        var email = data.Result!.Email;
        var token = DefaultConfigs.GenerateToken(email, password);
        var leaveData = _leaveService.GetLeaveBalanceAsync(employeeNo); // returns all users leave
        return Ok(
            new DefaultConfigs.DefaultResponse(
                DefaultConfigs.STATUS_SUCCESS,
                "Request processed successfully",
                token,
                data.Result!,
                true
                )
            );


    }
    catch (Exception ex)
    {
        Console.WriteLine($"Failed to login user {employeeNo}", ex.ToString());
        return BadRequest(new DefaultConfigs.DefaultResponse(
            DefaultConfigs.STATUS_FAIL,
            DefaultConfigs.ERROR_MESSAGE,
            ex.ToString(),
            null,
            false
            ));
    }
}
*/
