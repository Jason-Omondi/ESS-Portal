using Microsoft.EntityFrameworkCore;
using NexusEcom.Data.Context;
using NexusEcom.Data.Entities;
using NexusEcom.DataAccess.Repositories.Interfaces;

namespace NexusEcom.Data.Repositories
{
    public class LeaveRepository : ILeaveRepository
    {
        private readonly AppDbContext _context;

        public LeaveRepository(AppDbContext context)
        {
            _context = context;
        }

        public Task<LeaveBalance?> GetLeaveBalanceByEmployeeIdAsync(string employeeId) =>
            _context.LeaveBalances.AsNoTracking()
                .OrderBy(lb => lb.LeaveTypeId)
                .FirstOrDefaultAsync(lb => lb.EmployeeId == employeeId);

        public Task<LeaveBalance?> GetLeaveBalanceAsync(string employeeId, int leaveTypeId) =>
            _context.LeaveBalances.AsNoTracking()
                .FirstOrDefaultAsync(lb => lb.EmployeeId == employeeId && lb.LeaveTypeId == leaveTypeId);

        public async Task<int> GetPendingDaysAsync(int leaveBalanceId) =>
            await _context.Leaves
                .Where(l => l.leaveBalanceId == leaveBalanceId && l.Status == LeaveStatus.Pending)
                .SumAsync(l => (int?)l.TotalDays) ?? 0;

        public async Task AddLeaveRequestAsync(Leave leave)
        {
            ArgumentNullException.ThrowIfNull(leave);
            _context.Leaves.Add(leave);
            await _context.SaveChangesAsync();
        }

        public Task<List<Leave>> GetLeaveRequestsByEmployeeIdAsync(string employeeId) =>
            _context.Leaves.AsNoTracking()
                .Where(l => l.EmployeeId == employeeId)
                .OrderByDescending(l => l.CreatedAt)
                .ToListAsync();

        public Task<List<Leave>> GetAllLeaveRequestsAsync(int pageNumber, int pageSize) =>
            _context.Leaves.AsNoTracking()
                .Include(l => l.LeaveBalance)
                .OrderByDescending(l => l.CreatedAt)
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

        public async Task UpdateLeaveStatusAsync(int leaveId, string status)
        {
            var leave = await _context.Leaves
                .Include(l => l.LeaveBalance)
                .FirstOrDefaultAsync(l => l.LeaveId == leaveId)
                ?? throw new KeyNotFoundException("Leave request not found.");

            if (leave.Status != LeaveStatus.Pending)
                throw new InvalidOperationException($"Leave request is already {leave.Status}.");

            if (status == LeaveStatus.Approved)
            {
                var balance = leave.LeaveBalance!;
                if (balance.RemainingDays < leave.TotalDays)
                    throw new InvalidOperationException("Not enough leave days remaining to approve this request.");

                balance.RemainingDays -= leave.TotalDays;
                balance.ConsumedDays += leave.TotalDays;
            }

            leave.Status = status;
            leave.UpdatedAt = DateTime.UtcNow;

            // Status and RemainingDays are concurrency tokens: if two managers act on the same request
            // (or the same balance) at once, the second save fails instead of double-deducting.
            await _context.SaveChangesAsync();
        }

        public Task<List<Leave>> GetLeavesByCriteriaAsync(DateTime startDate, DateTime endDate, string? employeeId, int? leaveTypeId)
        {
            var query = _context.Leaves.AsNoTracking()
                .Where(l => l.StartDate >= startDate && l.EndDate <= endDate);

            if (employeeId != null)
                query = query.Where(l => l.EmployeeId == employeeId);

            if (leaveTypeId.HasValue)
                query = query.Where(l => l.LeaveTypeId == leaveTypeId);

            return query.OrderBy(l => l.StartDate).Take(1000).ToListAsync();
        }
    }
}
