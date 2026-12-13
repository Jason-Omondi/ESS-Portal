using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using NexusEcom.Data.Entities;

namespace NexusEcom.Data.Context
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

        public DbSet<User> Users => Set<User>();
        public DbSet<LeaveBalance> LeaveBalances => Set<LeaveBalance>();
        public DbSet<Leave> Leaves => Set<Leave>();

        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            // PostgreSQL stores 'timestamp with time zone' and only accepts UTC values.
            // Every DateTime is normalised to UTC on the way in and marked UTC on the way out.
            configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
            configurationBuilder.Properties<DateTime?>().HaveConversion<NullableUtcDateTimeConverter>();
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<User>(entity =>
            {
                entity.HasKey(u => u.UserId);
                entity.Property(u => u.Email).IsRequired().HasMaxLength(255);
                entity.Property(u => u.EmployeeNumber).IsRequired().HasMaxLength(50);
                entity.Property(u => u.FullName).IsRequired().HasMaxLength(100);
                entity.Property(u => u.PasswordHash).HasMaxLength(100);
                entity.Property(u => u.PhoneNumber).IsRequired().HasMaxLength(30);
                entity.Property(u => u.Role).IsRequired().HasMaxLength(20);
                entity.Property(u => u.ActivationCodeHash).HasMaxLength(100);
                entity.HasIndex(u => u.EmployeeNumber).IsUnique();
                entity.HasIndex(u => u.Email).IsUnique();
            });

            modelBuilder.Entity<LeaveBalance>(entity =>
            {
                entity.HasKey(lb => lb.leaveBalanceId);
                entity.Property(lb => lb.EmployeeId).IsRequired().HasMaxLength(50);
                // Concurrency tokens: an UPDATE only succeeds if neither value changed since it was read,
                // so two requests can't both reserve or approve against the same balance.
                entity.Property(lb => lb.RemainingDays).IsConcurrencyToken();
                entity.Property(lb => lb.PendingDays).IsConcurrencyToken();
                entity.HasIndex(lb => new { lb.EmployeeId, lb.LeaveTypeId }).IsUnique();
            });

            modelBuilder.Entity<Leave>(entity =>
            {
                entity.HasKey(l => l.LeaveId);
                entity.Property(l => l.EmployeeId).IsRequired().HasMaxLength(50);
                entity.Property(l => l.Status).HasMaxLength(20).IsRequired().IsConcurrencyToken();
                entity.HasIndex(l => new { l.EmployeeId, l.CreatedAt });

                entity.HasOne(l => l.LeaveBalance)
                    .WithMany(lb => lb.Leaves)
                    .HasForeignKey(l => l.leaveBalanceId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            // No HasData here: the production database starts empty apart from the bootstrap admin
            // (created at startup), and demo employees are only added in Development (DevDataSeeder).
        }

        private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
            v => ToUtc(v),
            v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        private sealed class NullableUtcDateTimeConverter() : ValueConverter<DateTime?, DateTime?>(
            v => v.HasValue ? ToUtc(v.Value) : v,
            v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

        // Local times are converted; unspecified ones (e.g. a "2027-01-11" leave date from JSON) keep their wall-clock value.
        private static DateTime ToUtc(DateTime v) => v.Kind switch
        {
            DateTimeKind.Utc => v,
            DateTimeKind.Local => v.ToUniversalTime(),
            _ => DateTime.SpecifyKind(v, DateTimeKind.Utc)
        };
    }
}
