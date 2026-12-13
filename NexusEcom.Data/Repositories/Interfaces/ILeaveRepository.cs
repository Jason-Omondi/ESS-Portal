using NexusEcom.Data.Entities;

namespace NexusEcom.DataAccess.Repositories.Interfaces
{
    public interface ILeaveRepository
    {
        Task<LeaveBalance?> GetLeaveBalanceByEmployeeIdAsync(string employeeId);
        Task<LeaveBalance?> GetLeaveBalanceAsync(string employeeId, int leaveTypeId);
        Task<int> GetPendingDaysAsync(int leaveBalanceId);
        Task AddLeaveRequestAsync(Leave leave);
        Task<List<Leave>> GetLeaveRequestsByEmployeeIdAsync(string employeeId);
        Task<List<Leave>> GetAllLeaveRequestsAsync(int pageNumber, int pageSize);

        /// <summary>
        /// Moves a Pending request to Approved or Rejected. Approval deducts the days from the balance.
        /// Throws KeyNotFoundException, InvalidOperationException (not pending / not enough days) or
        /// DbUpdateConcurrencyException (someone else changed it at the same time).
        /// </summary>
        Task UpdateLeaveStatusAsync(int leaveId, string status);

        Task<List<Leave>> GetLeavesByCriteriaAsync(DateTime startDate, DateTime endDate, string? employeeId, int? leaveTypeId);
    }
}
