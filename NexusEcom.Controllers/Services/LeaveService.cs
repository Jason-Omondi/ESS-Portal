using AutoMapper;
using Microsoft.Extensions.Logging;
using NexusEcom.Controllers.Services.Interfaces;
using NexusEcom.Data.DataTransferObjects;
using NexusEcom.Data.Entities;
using NexusEcom.DataAccess.Repositories.Interfaces;

namespace NexusEcom.Controllers.Services
{
    public class LeaveService : ILeaveService
    {
        private const int MaxDaysPerRequest = 90;

        private readonly ILeaveRepository _leaveRepository;
        private readonly IMapper _mapper;
        private readonly ILogger<LeaveService> _logger;

        public LeaveService(ILeaveRepository leaveRepository, IMapper mapper, ILogger<LeaveService> logger)
        {
            _leaveRepository = leaveRepository;
            _mapper = mapper;
            _logger = logger;
        }

        public async Task<LeaveBalanceDto> GetLeaveBalanceAsync(string employeeId)
        {
            if (string.IsNullOrWhiteSpace(employeeId))
                throw new ArgumentException("Employee ID cannot be empty.", nameof(employeeId));

            var leaveBalance = await _leaveRepository.GetLeaveBalanceByEmployeeIdAsync(employeeId)
                ?? throw new KeyNotFoundException($"Leave balance not found for employee {employeeId}");

            return _mapper.Map<LeaveBalanceDto>(leaveBalance);
        }

        public async Task<List<LeaveResponseDto>> GetLeaveRequestsByEmployeeIdAsync(string employeeId)
        {
            if (string.IsNullOrWhiteSpace(employeeId))
                throw new ArgumentException("Employee ID cannot be empty.", nameof(employeeId));

            var leaves = await _leaveRepository.GetLeaveRequestsByEmployeeIdAsync(employeeId);
            return _mapper.Map<List<LeaveResponseDto>>(leaves);
        }

        public async Task SubmitLeaveRequestAsync(CreateLeaveDto leaveDto)
        {
            ArgumentNullException.ThrowIfNull(leaveDto);
            if (string.IsNullOrWhiteSpace(leaveDto.EmployeeId))
                throw new ArgumentException("Employee ID is required.");

            var start = leaveDto.StartDate.Date;
            var end = leaveDto.EndDate.Date;
            if (start > end)
                throw new ArgumentException("Leave start date must be before or equal to end date.");

            var days = (end - start).Days + 1; // inclusive, same rule the responses use
            if (days > MaxDaysPerRequest)
                throw new ArgumentException($"A single request can cover at most {MaxDaysPerRequest} days.");

            // Every request belongs to a balance (the database enforces this with a foreign key).
            var balance = await _leaveRepository.GetLeaveBalanceAsync(leaveDto.EmployeeId, leaveDto.LeaveTypeId)
                ?? throw new ArgumentException("You have no leave balance for this leave type.");

            var pending = await _leaveRepository.GetPendingDaysAsync(balance.leaveBalanceId);
            if (days > balance.RemainingDays - pending)
                throw new ArgumentException(
                    $"Not enough leave days: {balance.RemainingDays} remaining, {pending} already requested, {days} asked for.");

            var now = DateTime.UtcNow;
            await _leaveRepository.AddLeaveRequestAsync(new Leave
            {
                EmployeeId = balance.EmployeeId,
                leaveBalanceId = balance.leaveBalanceId,
                LeaveTypeId = balance.LeaveTypeId,
                StartDate = start,
                EndDate = end,
                TotalDays = days,
                Status = LeaveStatus.Pending,
                CreatedAt = now,
                UpdatedAt = now
            });

            _logger.LogInformation("Leave request for {EmployeeId}: {Days} days from {Start:yyyy-MM-dd}", balance.EmployeeId, days, start);
        }

        public Task UpdateLeaveStatusAsync(int leaveId, string status)
        {
            if (leaveId <= 0)
                throw new ArgumentException("Invalid leave ID.", nameof(leaveId));
            if (status != LeaveStatus.Approved && status != LeaveStatus.Rejected)
                throw new ArgumentException("Status must be Approved or Rejected.", nameof(status));

            return _leaveRepository.UpdateLeaveStatusAsync(leaveId, status);
        }

        public async Task<List<LeaveResponseDto>> GetAllLeaveRequestsAsync(int pageNumber, int pageSize)
        {
            var leaves = await _leaveRepository.GetAllLeaveRequestsAsync(pageNumber, pageSize);
            return _mapper.Map<List<LeaveResponseDto>>(leaves);
        }

        public async Task<List<LeaveResponseDto>> GetLeavesByCriteriaAsync(DateTime startDate, DateTime endDate, string? employeeId, int? leaveTypeId)
        {
            if (startDate > endDate)
                throw new ArgumentException("Start date must be before or equal to end date.");

            var leaves = await _leaveRepository.GetLeavesByCriteriaAsync(startDate, endDate, employeeId, leaveTypeId);
            return _mapper.Map<List<LeaveResponseDto>>(leaves);
        }
    }
}
