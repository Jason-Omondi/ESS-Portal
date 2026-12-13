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

        // One employee's requests rarely collide; when they do, a few short, jittered retries settle it.
        private const int MaxSubmitAttempts = 10;

        public async Task<Leave> SubmitLeaveRequestAsync(string employeeId, int leaveTypeId, DateTime start, DateTime end, int days)
        {
            for (var attempt = 1; ; attempt++)
            {
                var balance = await _context.LeaveBalances
                    .FirstOrDefaultAsync(lb => lb.EmployeeId == employeeId && lb.LeaveTypeId == leaveTypeId)
                    ?? throw new ArgumentException("You have no leave balance for this leave type.");

                var available = balance.RemainingDays - balance.PendingDays;
                if (days > available)
                    throw new ArgumentException(
                        $"Not enough leave days: {balance.RemainingDays} remaining, {balance.PendingDays} already requested, {days} asked for.");

                // Reserve the days and add the request in ONE save (one transaction). PendingDays and
                // RemainingDays are concurrency tokens, so if another request changed this balance since we
                // read it, the UPDATE matches no row and EF throws instead of over-reserving.
                balance.PendingDays += days;
                var now = DateTime.UtcNow;
                var leave = new Leave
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
                };
                _context.Leaves.Add(leave);

                try
                {
                    await _context.SaveChangesAsync();
                    return leave;
                }
                catch (DbUpdateConcurrencyException) when (attempt < MaxSubmitAttempts)
                {
                    // Someone else changed the balance first: forget our changes and re-check with fresh numbers.
                    _context.ChangeTracker.Clear();
                    await Task.Delay(Random.Shared.Next(5, 25 * attempt));
                }
            }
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

            var balance = leave.LeaveBalance!;
            if (status == LeaveStatus.Approved)
            {
                if (balance.RemainingDays < leave.TotalDays)
                    throw new InvalidOperationException("Not enough leave days remaining to approve this request.");

                balance.RemainingDays -= leave.TotalDays;
                balance.ConsumedDays += leave.TotalDays;
            }

            // Approved or rejected, the request no longer holds a reservation.
            balance.PendingDays = Math.Max(0, balance.PendingDays - leave.TotalDays);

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
