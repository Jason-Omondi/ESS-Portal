
namespace NexusEcom.Data.Entities
{
    public static class LeaveStatus
    {
        public const string Pending = "Pending";
        public const string Approved = "Approved";
        public const string Rejected = "Rejected";
        public static readonly string[] All = { Pending, Approved, Rejected };
    }

    public class Leave
    {
        public int LeaveId { get; set; } // Primary Key
        public string EmployeeId { get; set; } = string.Empty;
        public int leaveBalanceId { get; set; } // FK
        public int LeaveTypeId { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public int TotalDays { get; set; }
        public string Status { get; set; } = LeaveStatus.Pending;
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }

        public LeaveBalance? LeaveBalance { get; set; }
    }

    public class LeaveBalance
    {
        public int leaveBalanceId { get; set; } // Primary Key
        public string EmployeeId { get; set; } = string.Empty;

        public int LeaveTypeId { get; set; }

        public int TotalEntitlementDays { get; set; }
        public int RemainingDays { get; set; }
        public int ConsumedDays { get; set; }
        public int CarriedForwardDays { get; set; }

        // Days held by Pending requests. Reserved on submit, released on reject, moved to Consumed on approve.
        // Kept on the balance row (a concurrency token) so simultaneous submits can't over-reserve.
        public int PendingDays { get; set; }

        public ICollection<Leave> Leaves { get; set; } = new List<Leave>();
    }
}
