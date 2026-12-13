using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NexusEcom.Data.Entities;
using NexusEcom.Controllers.Services.Interfaces;
using NexusEcom.Data.DataTransferObjects;
using NexusEcom.Utils;


namespace NexusEcom.Controllers.Endpoints
{
    [ApiController]
    [Route("[controller]")]
    [Authorize]
    public class LeaveApplicationController : ControllerBase
    {
        private const string ManagerRoles = DefaultConfigs.ROLE_ADMIN + "," + DefaultConfigs.ROLE_HR;
        // A pending request can be approved or rejected; nothing can be set back to Pending.
        private static readonly string[] AllowedStatuses = { LeaveStatus.Approved, LeaveStatus.Rejected };

        private readonly ILeaveService _leaveService;
        private readonly ILogger _logger;

        public LeaveApplicationController(ILeaveService leaveService, ILogger<LeaveApplicationController> logger)
        {
            _leaveService = leaveService;
            _logger = logger;
        }

        // The caller's employee number, taken from the validated token - never from the request.
        private string? CurrentEmployeeNumber => User.FindFirst(DefaultConfigs.CLAIM_EMPLOYEE_NUMBER)?.Value;

        private bool IsManager => User.IsInRole(DefaultConfigs.ROLE_ADMIN) || User.IsInRole(DefaultConfigs.ROLE_HR);

        // Employees may only access their own records; Admin/HR may access anyone's.
        private bool CanAccess(string? employeeId) =>
            IsManager || (!string.IsNullOrEmpty(employeeId) &&
                          string.Equals(employeeId, CurrentEmployeeNumber, StringComparison.OrdinalIgnoreCase));

        private ObjectResult ForbiddenResponse() =>
            StatusCode(403, new DefaultConfigs.DefaultResponse(
                DefaultConfigs.STATUS_FAIL, "You are not allowed to access this employee's leave records.", null, null, false));

        [HttpGet("balance/{employeeId}", Name = "GetLeaveBalance")]
        public async Task<IActionResult> GetLeaveBalance(string employeeId)
        {
            if (!CanAccess(employeeId)) return ForbiddenResponse();

            try
            {
                var leaveBalance = await _leaveService.GetLeaveBalanceAsync(employeeId);

                return Ok(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_SUCCESS,
                    "Request processed successfully!",
                    "",
                    leaveBalance,
                    true
                    ));
            }
            catch (KeyNotFoundException ex)
            {
                _logger.LogWarning(ex.Message);
                return NotFound(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL,
                    "Leave balance not found.",
                    null,
                    null,
                    false
                    ));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching leave balance");
                return StatusCode(500, new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_ERROR, DefaultConfigs.ERROR_MESSAGE, null, null, false));
            }
        }

        [HttpGet("requests/{employeeId}", Name = "GetLeaveRequestsByEmployee")]
        public async Task<IActionResult> GetLeaveRequests(string employeeId)
        {
            if (!CanAccess(employeeId)) return ForbiddenResponse();

            try
            {
                var leaveRequest = await _leaveService.GetLeaveRequestsByEmployeeIdAsync(employeeId);

                return Ok(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_SUCCESS,
                    "Request processed successfully!",
                    "",
                    leaveRequest,
                    true
                    ));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching leave requests");
                return StatusCode(500, new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL, DefaultConfigs.ERROR_MESSAGE, null, null, false));
            }
        }

        [HttpPost("submit", Name = "SubmitLeaveRequest")]
        public async Task<IActionResult> SubmitLeaveRequest([FromBody] CreateLeaveDto leaveDto)
        {
            try
            {
                if (leaveDto == null)
                    return BadRequest(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_ERROR, "Leave request data is required.", null, null, false));

                // Employees can only apply for themselves; Admin/HR may file on someone's behalf.
                if (!IsManager || string.IsNullOrWhiteSpace(leaveDto.EmployeeId))
                    leaveDto.EmployeeId = CurrentEmployeeNumber!;

                await _leaveService.SubmitLeaveRequestAsync(leaveDto);

                // Return only that employee's requests (previously returned every employee's leave).
                var leavedata = await _leaveService.GetLeaveRequestsByEmployeeIdAsync(leaveDto.EmployeeId);

                return Ok(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_SUCCESS,
                    "Request submitted successfully",
                    "",
                    leavedata,
                    true
                    ));
            }
            catch (ArgumentException ex)
            {
                // Validation messages raised by LeaveService - safe to show.
                _logger.LogWarning(ex.Message);
                return BadRequest(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_ERROR, ex.Message, null, null, false));
            }
            catch (DbUpdateConcurrencyException)
            {
                // Still conflicting after several retries (a burst on the same balance): ask the client to retry.
                return Conflict(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL, "Your leave balance is being updated by another request. Please try again.", null, null, false));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error submitting leave request");
                return StatusCode(500, new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL, DefaultConfigs.ERROR_MESSAGE, null, null, false));
            }
        }

        // Approving/rejecting leave is a manager action.
        [HttpPut("status/{leaveId}", Name = "UpdateLeaveStatus")]
        [Authorize(Roles = ManagerRoles)]
        public async Task<IActionResult> UpdateLeaveStatus(int leaveId, [FromBody] LeaveResponseDto request)
        {
            try
            {
                var status = AllowedStatuses.FirstOrDefault(s => string.Equals(s, request?.Status, StringComparison.OrdinalIgnoreCase));
                if (status == null)
                {
                    return BadRequest(new DefaultConfigs.DefaultResponse(
                        DefaultConfigs.STATUS_ERROR, $"Status must be one of: {string.Join(", ", AllowedStatuses)}.", null, null, false));
                }

                // The route id is authoritative; ignore any LeaveId in the body.
                await _leaveService.UpdateLeaveStatusAsync(leaveId, status);
                request!.Status = status;
                _logger.LogInformation("Leave {LeaveId} set to {Status} by {User}", leaveId, request.Status, User.Identity?.Name);

                var updatedData = string.IsNullOrWhiteSpace(request.EmployeeId)
                    ? null
                    : await _leaveService.GetLeaveRequestsByEmployeeIdAsync(request.EmployeeId);

                return Ok(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_SUCCESS,
                    "Request processed successfully!",
                    "",
                    updatedData,
                    true
                    ));
            }
            catch (ArgumentException ex)
            {
                _logger.LogWarning(ex.Message);
                return BadRequest(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL, ex.Message, null, null, false));
            }
            catch (KeyNotFoundException)
            {
                return NotFound(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL, "Leave request not found.", null, null, false));
            }
            catch (InvalidOperationException ex)
            {
                // Already decided, or not enough days left.
                return Conflict(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL, ex.Message, null, null, false));
            }
            catch (DbUpdateConcurrencyException)
            {
                return Conflict(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL, "This request was changed by someone else at the same time. Reload and try again.", null, null, false));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating leave status");
                return StatusCode(500, new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL, DefaultConfigs.ERROR_MESSAGE, null, null, false));
            }
        }

        // Every employee's leave - managers only (was anonymous).
        [HttpGet("all", Name = "GetAllLeaveRequests")]
        [Authorize(Roles = ManagerRoles)]
        public async Task<IActionResult> GetAllLeaveRequests(int pageNumber = 1, int pageSize = 100)
        {
            try
            {
                pageNumber = Math.Max(1, pageNumber);
                pageSize = Math.Clamp(pageSize, 1, 500);
                var leaveRequest = await _leaveService.GetAllLeaveRequestsAsync(pageNumber, pageSize);
                return Ok(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_SUCCESS,
                    "Request processed successfully!",
                    "",
                    leaveRequest,
                    true
                    ));
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Error fetching all requests!");
                return StatusCode(500, new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_ERROR, DefaultConfigs.ERROR_MESSAGE, null, null, false));
            }
        }

        [HttpGet("filter", Name = "GetLeavesByCriteria")]
        public async Task<IActionResult> GetLeavesByCriteria([FromQuery] LeaveResponseDto request)
        {
            try
            {
                // Non-managers can only filter their own leave.
                var employeeId = IsManager ? request.EmployeeId : CurrentEmployeeNumber;

                var leaveRequest = await _leaveService.GetLeavesByCriteriaAsync(
                    request.StartDate,
                    request.EndDate,
                    employeeId,
                    request.LeaveTypeId);

                return Ok(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_SUCCESS,
                    "Request processed successfully!",
                    "",
                    leaveRequest,
                    true
                    ));
            }
            catch (ArgumentException ex)
            {
                _logger.LogWarning(ex.Message);
                return BadRequest(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_ERROR, ex.Message, null, null, false));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error filtering leave requests");
                return StatusCode(500, new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL, DefaultConfigs.ERROR_MESSAGE, null, null, false));
            }
        }
    }
}

