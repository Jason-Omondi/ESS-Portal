using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NexusEcom.Data.Context;
using NexusEcom.Data.DataTransferObjects;
using NexusEcom.Data.Entities;
using NexusEcom.Data.Repositories.Interfaces;
using System.Security.Cryptography;

namespace NexusEcom.Data.Repositories
{
    public class UserRepository : IUserRepository
    {
        // Lockout policy: 5 wrong passwords lock the account for 15 minutes.
        private const int MaxFailedLogins = 5;
        private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

        // Verified when the employee doesn't exist or has no password, so a login takes the same time
        // either way and response timing can't reveal which employee numbers are registered.
        private static readonly string DummyHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N"));

        // Unambiguous characters only (no 0/O, 1/I/L) so codes can be read out or typed by hand.
        private const string ActivationAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

        private readonly AppDbContext db;
        private readonly ILogger<UserRepository> logger;

        public UserRepository(AppDbContext db, ILogger<UserRepository> logger)
        {
            this.db = db;
            this.logger = logger;
        }

        public Task<User?> GetByEmailAsync(string email) =>
            db.Users.FirstOrDefaultAsync(u => u.Email == email);

        public Task<User?> GetByEmpNoAsync(string empNo) =>
            db.Users.FirstOrDefaultAsync(u => u.EmployeeNumber == empNo);

        public async Task<List<UserDto>> GetAllUsersAsync(int pageNumber, int pageSize)
        {
            return await db.Users
                .AsNoTracking()
                .OrderBy(u => u.EmployeeNumber)
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .Select(user => new UserDto
                {
                    Email = user.Email,
                    EmployeeNumber = user.EmployeeNumber,
                    Role = user.Role,
                    FullName = user.FullName,
                    PhoneNumber = user.PhoneNumber,
                })
                .ToListAsync();
        }

        public async Task<bool> CreateEmployeeAsync(CreateEmployeeDto e)
        {
            var number = e.EmployeeNumber.Trim().ToUpperInvariant();
            var email = e.Email.Trim().ToLowerInvariant();
            if (await db.Users.AnyAsync(u => u.EmployeeNumber == number || u.Email == email))
                return false;

            var now = DateTime.UtcNow;
            db.Users.Add(new User
            {
                EmployeeNumber = number,
                Email = email,
                FullName = e.FullName.Trim(),
                PhoneNumber = e.PhoneNumber.Trim(),
                Role = e.Role,
                CreatedAt = now,
                TokensValidAfter = now
            });
            db.LeaveBalances.Add(new LeaveBalance
            {
                EmployeeId = number,
                LeaveTypeId = 1, // annual leave
                TotalEntitlementDays = e.AnnualLeaveDays,
                RemainingDays = e.AnnualLeaveDays
            });

            try
            {
                await db.SaveChangesAsync();
                return true;
            }
            catch (DbUpdateException ex)
            {
                // A concurrent request created the same employee number or email (unique indexes).
                logger.LogWarning(ex, "Could not create employee {EmployeeNumber}", number);
                return false;
            }
        }

        public async Task<bool> UpdateUserAsync(UserDto user)
        {
            var existingUser = await db.Users.FirstOrDefaultAsync(u => u.EmployeeNumber == user.EmployeeNumber);
            if (existingUser == null) return false;

            if (!string.IsNullOrWhiteSpace(user.Email))
                existingUser.Email = user.Email.Trim().ToLowerInvariant();

            // Role values are validated by the (admin-only) controller before reaching here.
            if (!string.IsNullOrWhiteSpace(user.Role) && user.Role != existingUser.Role)
            {
                existingUser.Role = user.Role;
                existingUser.TokensValidAfter = DateTime.UtcNow; // old tokens carry the old role
            }

            if (!string.IsNullOrWhiteSpace(user.FullName))
                existingUser.FullName = user.FullName.Trim();

            if (!string.IsNullOrWhiteSpace(user.PhoneNumber))
                existingUser.PhoneNumber = user.PhoneNumber.Trim();

            // EmployeeNumber is the identifier used for lookups, tokens and leave records - not editable.
            try
            {
                await db.SaveChangesAsync();
                return true;
            }
            catch (DbUpdateException ex)
            {
                logger.LogWarning(ex, "Could not update user {EmployeeNumber}", user.EmployeeNumber);
                return false;
            }
        }

        public async Task<bool> DeleteUserAsync(string employeeId)
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.EmployeeNumber == employeeId);
            if (user == null) return false;

            db.Users.Remove(user);
            await db.SaveChangesAsync();
            return true;
        }

        public async Task<LoginOutcome> ValidateUserPasswordAsync(string employeeNo, string password)
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.EmployeeNumber == employeeNo);
            var now = DateTime.UtcNow;

            if (user == null || string.IsNullOrEmpty(user.PasswordHash))
            {
                BCrypt.Net.BCrypt.Verify(password, DummyHash); // equalise timing
                return LoginOutcome.InvalidCredentials;
            }

            if (user.LockoutEndsAt > now)
            {
                BCrypt.Net.BCrypt.Verify(password, DummyHash);
                return LoginOutcome.LockedOut;
            }

            if (!BCrypt.Net.BCrypt.Verify(password, user.PasswordHash))
            {
                user.FailedLoginCount++;
                if (user.FailedLoginCount >= MaxFailedLogins)
                {
                    user.LockoutEndsAt = now.Add(LockoutDuration);
                    user.FailedLoginCount = 0;
                    logger.LogWarning("Account {EmployeeNumber} locked after {Count} failed logins", employeeNo, MaxFailedLogins);
                }
                await db.SaveChangesAsync();
                return LoginOutcome.InvalidCredentials;
            }

            user.FailedLoginCount = 0;
            user.LockoutEndsAt = null;
            user.LastLogin = now;
            await db.SaveChangesAsync();
            return LoginOutcome.Success;
        }

        public async Task<bool> IsTokenStillValidAsync(string employeeNo, string role, DateTime issuedAtUtc)
        {
            var user = await db.Users.AsNoTracking()
                .Where(u => u.EmployeeNumber == employeeNo)
                .Select(u => new { u.Role, u.TokensValidAfter })
                .FirstOrDefaultAsync();

            if (user == null || user.Role != role) return false;

            // JWT times have one-second precision.
            var validAfter = user.TokensValidAfter.AddTicks(-(user.TokensValidAfter.Ticks % TimeSpan.TicksPerSecond));
            return issuedAtUtc >= validAfter;
        }

        /// <summary>
        /// Activates an employee account. Knowing an employee number is NOT enough: the caller must
        /// also present the one-time activation code an administrator issued for that employee.
        /// </summary>
        public async Task<bool> RegisterUserIfUserExists(string employeeNo, string activationCode, string password)
        {
            var existingUser = await db.Users.FirstOrDefaultAsync(u => u.EmployeeNumber == employeeNo);

            if (existingUser == null || !string.IsNullOrWhiteSpace(existingUser.PasswordHash))
            {
                BCrypt.Net.BCrypt.Verify(activationCode, DummyHash); // same timing for unknown / already registered
                return false;
            }

            if (string.IsNullOrWhiteSpace(activationCode)
                || string.IsNullOrEmpty(existingUser.ActivationCodeHash)
                || existingUser.ActivationCodeExpiresAt == null
                || existingUser.ActivationCodeExpiresAt <= DateTime.UtcNow
                || !BCrypt.Net.BCrypt.Verify(activationCode.Trim().ToUpperInvariant(), existingUser.ActivationCodeHash))
            {
                return false;
            }

            existingUser.PasswordHash = BCrypt.Net.BCrypt.HashPassword(password);
            // One-time use: the code is consumed on successful activation.
            existingUser.ActivationCodeHash = null;
            existingUser.ActivationCodeExpiresAt = null;
            existingUser.TokensValidAfter = DateTime.UtcNow;

            await db.SaveChangesAsync();
            return true;
        }

        /// <summary>
        /// Generates a one-time activation code for an employee who has not registered yet.
        /// Only a BCrypt hash is stored; the plain code is returned once so an admin/HR can hand it over.
        /// Returns null when the employee does not exist or is already registered.
        /// </summary>
        public async Task<string?> IssueActivationCodeAsync(string employeeNo, TimeSpan validFor)
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.EmployeeNumber == employeeNo);
            if (user == null || !string.IsNullOrWhiteSpace(user.PasswordHash))
                return null;

            var code = RandomNumberGenerator.GetString(ActivationAlphabet, 12);
            user.ActivationCodeHash = BCrypt.Net.BCrypt.HashPassword(code);
            user.ActivationCodeExpiresAt = DateTime.UtcNow.Add(validFor);
            await db.SaveChangesAsync();
            return code;
        }

        public async Task<bool> ChangePasswordAsync(string employeeNo, string currentPassword, string newPassword)
        {
            if (await ValidateUserPasswordAsync(employeeNo, currentPassword) != LoginOutcome.Success)
                return false;

            var user = await db.Users.FirstAsync(u => u.EmployeeNumber == employeeNo);
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
            user.TokensValidAfter = DateTime.UtcNow; // sign out every other session
            await db.SaveChangesAsync();
            return true;
        }

        public async Task EnsureBootstrapAdminAsync(string employeeNo, string email, string password)
        {
            var admin = await db.Users.FirstOrDefaultAsync(u => u.EmployeeNumber == employeeNo);
            var now = DateTime.UtcNow;
            if (admin == null)
            {
                admin = new User
                {
                    EmployeeNumber = employeeNo,
                    Email = email,
                    FullName = "System Admin",
                    PhoneNumber = "-",
                    Role = "Admin",
                    CreatedAt = now
                };
                db.Users.Add(admin);
            }

            // Only the first time: a password the admin has since changed is never overwritten on restart.
            if (string.IsNullOrEmpty(admin.PasswordHash))
            {
                admin.PasswordHash = BCrypt.Net.BCrypt.HashPassword(password);
                admin.TokensValidAfter = now;
                logger.LogInformation("Bootstrap admin {EmployeeNumber} initialised", employeeNo);
            }

            await db.SaveChangesAsync();
        }
    }
}
