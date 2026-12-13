using NexusEcom.Data.Entities;

namespace NexusEcom.DataAccess.Repositories.Interfaces
{
    public interface ILeaveRepository
    {
        Task<LeaveBalance?> GetLeaveBalanceByEmployeeIdAsync(string employeeId);
        /// <summary>
        /// Atomically reserves the request's days on the employee's balance and saves it as Pending.
        /// Simultaneous requests can't over-reserve: a conflicting save is retried against fresh numbers.
        /// Throws ArgumentException when there's no balance for the leave type or not enough days.
        /// </summary>
        Task<Leave> SubmitLeaveRequestAsync(string employeeId, int leaveTypeId, DateTime start, DateTime end, int days);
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
