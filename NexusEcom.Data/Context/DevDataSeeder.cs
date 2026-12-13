using NexusEcom.Data.Entities;

namespace NexusEcom.Data.Context
{
    /// <summary>
    /// Demo employees, balances and leave history for local development and tests only.
    /// Never runs against the production database. Uses a fixed random seed so every run looks the same.
    /// </summary>
    public static class DevDataSeeder
    {
        public static void Seed(AppDbContext db)
        {
            if (db.Users.Any(u => u.EmployeeNumber != "EMP000")) return;

            var rng = new Random(42);
            var now = DateTime.UtcNow;
            var names = new[] { "Alice", "Amondi", "Catherine", "David", "Kratos", "Tamre", "Grace", "Henry" };

            db.Users.AddRange(
                new User { Email = "john.mutemi@example.com", EmployeeNumber = "EMP001", FullName = "John Mtemi", Role = "Employee", CreatedAt = now, PhoneNumber = "254769711031" },
                new User { Email = "jane.awiyo@example.com", EmployeeNumber = "EMP002", FullName = "Jane Awiyo", Role = "Employee", CreatedAt = now, PhoneNumber = "254769711032" });

            for (var i = 3; i <= 30; i++)
            {
                var name = names[(i - 3) % names.Length];
                db.Users.Add(new User
                {
                    Email = $"{name.ToLowerInvariant()}{i}@company.co.ke",
                    EmployeeNumber = $"EMP{i:D3}",
                    FullName = $"{name} {i}",
                    Role = "Employee",
                    CreatedAt = now,
                    PhoneNumber = $"2547{i:D8}"
                });
            }

            for (var i = 1; i <= 30; i++)
            {
                var consumed = rng.Next(0, 10);
                var carried = rng.Next(0, 5);
                var balance = new LeaveBalance
                {
                    EmployeeId = $"EMP{i:D3}",
                    LeaveTypeId = 1,
                    TotalEntitlementDays = 21,
                    ConsumedDays = consumed,
                    CarriedForwardDays = carried,
                    RemainingDays = 21 - consumed + carried,
                    PendingDays = 5 // the Pending request seeded below
                };
                for (var j = 0; j < 2; j++)
                {
                    balance.Leaves.Add(new Leave
                    {
                        EmployeeId = balance.EmployeeId,
                        LeaveTypeId = 1,
                        StartDate = now.Date.AddDays(-10 * j),
                        EndDate = now.Date.AddDays(-10 * j + 4),
                        TotalDays = 5,
                        Status = j == 0 ? LeaveStatus.Pending : LeaveStatus.Approved,
                        CreatedAt = now.AddDays(-10 * j),
                        UpdatedAt = now.AddDays(-10 * j + 1)
                    });
                }
                db.LeaveBalances.Add(balance);
            }

            db.SaveChanges();
        }
    }
}
