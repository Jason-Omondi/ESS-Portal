
using Microsoft.EntityFrameworkCore;
using NexusEcom.Data.Context;
using NexusEcom.Data.DataTransferObjects;
using NexusEcom.Data.Entities;
using NexusEcom.Data.Repositories.Interfaces;
using System.Security.Cryptography.X509Certificates;

namespace NexusEcom.Data.Repositories
{
    public class UserRepository : IUserRepository
    {
        private readonly AppDbContext appDbContext;

        public UserRepository(AppDbContext appDbContext)
        {
            this.appDbContext = appDbContext;
        }

        public async Task<User?> GetByEmailAsync(string email)
        {
            try
            {
                return await appDbContext.Users.FirstOrDefaultAsync(u => u.Email == email);
            }
            catch (Exception ex)

            {
                Console.WriteLine($"Error retreiving user: {ex.Message}");
                return null;
            }
        }

        public async Task<User?> GetByEmpNoAsync(string empNo)
        {
            try
            {
                return await appDbContext.Users.FirstOrDefaultAsync(u => u.EmployeeNumber == empNo);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error retreiving user: {ex.Message}");
                return null;
            }
        }



        public async Task<bool> AddUserAsync(User user)
        {
            try
            {
                await appDbContext.Users.AddAsync(user);
                await appDbContext.SaveChangesAsync();
                return true;
            }
            catch (DbUpdateException ex)
            {
                Console.WriteLine($"Database update error while creating user: {ex.Message}");
                return false; // Operation failed
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error creating a user: {ex.Message}");
                return false;
            }

        }

        public async Task<bool> UpdateUserAsync(UserDto user)
        {
            try
            {
                if (user == null) 
                {
                    Console.WriteLine("Cannot update empty user bro!");
                    return false;
                }

                // UserId (int) is the key, so look up by employee number explicitly.
                var existingUser = await appDbContext.Users.FirstOrDefaultAsync(u => u.EmployeeNumber == user.EmployeeNumber);
                if (existingUser == null)
                {
                    Console.WriteLine($"User {user.EmployeeNumber} not found.");
                    return false;
                }

                if (!string.IsNullOrWhiteSpace(user.Email))
                    existingUser.Email = user.Email;

                //if (!string.IsNullOrWhiteSpace(user.PasswordHash))
                //    existingUser.PasswordHash = user.PasswordHash;

                // Role values are validated by the (admin-only) controller before reaching here.
                if (!string.IsNullOrWhiteSpace(user.Role))
                    existingUser.Role = user.Role;

                if (!string.IsNullOrWhiteSpace(user.FullName))
                    existingUser.FullName = user.FullName;

                if (!string.IsNullOrWhiteSpace(user.PhoneNumber))
                    existingUser.PhoneNumber = user.PhoneNumber;

                // EmployeeNumber is the identifier used for lookups, tokens and leave records - not editable here.

                appDbContext.Users.Update(existingUser);
                await appDbContext.SaveChangesAsync();
                return true;

            }
            catch (DbUpdateException ex)
            {
                Console.WriteLine($"Database update error while updating user ID {user.EmployeeNumber}: {ex.Message}");
                return false; // Operation failed
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Unexpected error in UpdateUserAsync: {ex.Message}");
                return false;
            }

        }

        public async Task<bool> DeleteUserAsync(string employeeId)
        {
            try
            {
                var user = await appDbContext.Users.FirstOrDefaultAsync(u => u.EmployeeNumber == employeeId);
                if (user == null)
                {
                    Console.WriteLine($"User with ID {employeeId} not found.");
                    return false; 
                }

                appDbContext.Users.Remove(user);
                await appDbContext.SaveChangesAsync();
                return true;
            }
            catch (DbUpdateException ex)
            {
                Console.WriteLine($"Database update error while deleting user ID {employeeId}: {ex.Message}");
                return false;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Unexpected error in DeleteUserAsync: {ex.Message}");
                return false;
            }
        }

        public async Task<List<UserDto>> GetAllUsersAsync(int pageNumber = 1, int pageSize = 10)
        {
            try
            {
                var list = await appDbContext.Users
                    .Skip((pageNumber - 1) * pageSize)
                    .Take(pageSize)
                    .ToListAsync();

                // Map each User entity to a UserDto
                var userDtos = list.Select(user => new UserDto
                {
                    Email = user.Email,
                    EmployeeNumber = user.EmployeeNumber,
                    Role = user.Role,
                    //UserId = user.UserId,
                    FullName = user.FullName,
                    PhoneNumber = user.PhoneNumber,
                    //CreatedAt = user.CreatedAt
                }).ToList();

                return userDtos;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error retrieving users: {ex.Message}");
                return new List<UserDto>();
            }
        }

        public async Task<List<User>> GetAllUsersAsync()
        {
            try
            {
                var data = await appDbContext.Users.ToListAsync();
                return data;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error retrieving users: {ex.Message}");
                return new List<User>(); // Return an empty list to ensure the calling code doesn't break
            }
        }

        public async Task<List<User>> GetAllUsersWithFiltersAsync(string? role = null, string? emailContains = null)
        {
            try
            {
                var query = appDbContext.Users.AsQueryable();

                if (!string.IsNullOrWhiteSpace(role))
                    query = query.Where(u => u.Role.Equals(role, StringComparison.OrdinalIgnoreCase));

                if (!string.IsNullOrWhiteSpace(emailContains))
                    query = query.Where(u => u.Email.Contains(emailContains, StringComparison.OrdinalIgnoreCase));

                return await query.ToListAsync();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error retrieving filtered users: {ex.Message}");
                return new List<User>();
            }
        }


        public async Task<bool> ValidateUserPasswordAsync(string email, string password)
        {
            try
            {

                var data = await appDbContext.Users.FirstOrDefaultAsync(u => u.EmployeeNumber == email);
                if (data == null)
                {
                    return false; // User not found
                }


                //extract current user by email
                var user = await GetByEmailAsync(data.Email);
                if (user == null)
                {
                    return false; // User not found
                }

                return BCrypt.Net.BCrypt.Verify(password, user.PasswordHash); // Validate password hash
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error validating password: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> ResetPasswordAsync(int userId, string newPassword)
        {
            //TODO: email verification b4 password reset
            try
            {
                var user = await appDbContext.Users.FindAsync(userId);
                if (user == null)
                {
                    Console.WriteLine($"User with ID {userId} not found.");
                    return false;
                }

                user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
                appDbContext.Users.Update(user);
                await appDbContext.SaveChangesAsync();
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error resetting password: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> IsEmailRegisteredAsync(string email)
        {
            try
            {
                return await appDbContext.Users.AnyAsync(u => u.Email == email);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error checking if email is registered: {ex.Message}");
                return false;
            }
        }
    
        /// <summary>
        /// Activates an employee account. Knowing an employee number is NOT enough: the caller must
        /// also present the one-time activation code an administrator issued for that employee.
        /// </summary>
        public async Task<bool> RegisterUserIfUserExists(string employeeNo, string activationCode, string password)
        {
            try
            {
                var existingUser = await appDbContext.Users.FirstOrDefaultAsync(u => u.EmployeeNumber == employeeNo);

                if (existingUser == null)
                {
                    Console.WriteLine($"User is not part of us!");
                    return false;
                }

                //check if the existing user has a password, if so then user is already registered, if not then we can set password
                if(!string.IsNullOrWhiteSpace(existingUser.PasswordHash))
                {
                    Console.WriteLine($"User {employeeNo} is already registered!");
                    return false;
                }

                if (string.IsNullOrWhiteSpace(activationCode)
                    || string.IsNullOrEmpty(existingUser.ActivationCodeHash)
                    || existingUser.ActivationCodeExpiresAt == null
                    || existingUser.ActivationCodeExpiresAt <= DateTime.UtcNow
                    || !BCrypt.Net.BCrypt.Verify(activationCode.Trim().ToUpperInvariant(), existingUser.ActivationCodeHash))
                {
                    Console.WriteLine($"Invalid or expired activation code for {employeeNo}.");
                    return false;
                }

                existingUser.PasswordHash = BCrypt.Net.BCrypt.HashPassword(password);
                // One-time use: the code is consumed on successful activation.
                existingUser.ActivationCodeHash = null;
                existingUser.ActivationCodeExpiresAt = null;

                appDbContext.Users.Update(existingUser);
                await appDbContext.SaveChangesAsync();
                return true;

            }
            catch (DbUpdateException ex)
            {
                Console.WriteLine($"Database error during registration: {ex.Message}");
                return false;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error checking if email is registered: {ex.Message}");
                return false;
            }
        }

        // Unambiguous characters only (no 0/O, 1/I/L) so codes can be read out or typed by hand.
        private const string ActivationAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

        /// <summary>
        /// Generates a one-time activation code for an employee who has not registered yet.
        /// Only a BCrypt hash is stored; the plain code is returned once so an admin/HR can hand it over.
        /// Returns null when the employee does not exist or is already registered.
        /// </summary>
        public async Task<string?> IssueActivationCodeAsync(string employeeNo, TimeSpan validFor)
        {
            var user = await appDbContext.Users.FirstOrDefaultAsync(u => u.EmployeeNumber == employeeNo);
            if (user == null || !string.IsNullOrWhiteSpace(user.PasswordHash))
                return null;

            var code = System.Security.Cryptography.RandomNumberGenerator.GetString(ActivationAlphabet, 12);
            user.ActivationCodeHash = BCrypt.Net.BCrypt.HashPassword(code);
            user.ActivationCodeExpiresAt = DateTime.UtcNow.Add(validFor);
            await appDbContext.SaveChangesAsync();
            return code;
        }

        /// <summary>Sets a password directly (used only for the configured admin bootstrap at startup).</summary>
        public async Task<bool> SetPasswordAsync(string employeeNo, string password)
        {
            var user = await appDbContext.Users.FirstOrDefaultAsync(u => u.EmployeeNumber == employeeNo);
            if (user == null) return false;
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(password);
            user.ActivationCodeHash = null;
            user.ActivationCodeExpiresAt = null;
            await appDbContext.SaveChangesAsync();
            return true;
        }

    }
}


//public async Task<User?> GetByEmailAsync(string email)
//{
//    try
//    {
//        return await appDbContext.Users.FirstOrDefaultAsync(u => u.Email == email);
//    }
//    catch (Exception ex) 
//    {
//    Console.WriteLine(ex.Message);
//        throw;
//    }
//}

//public async Task AddUserAsync(User user)
//{
//    try
//    {
//        await appDbContext.Users.AddAsync(user);
//        await appDbContext.SaveChangesAsync();
//    }
//    catch (Exception ex)
//    {
//        Console.WriteLine(ex.ToString());
//        throw;
//    }

//}


//public async Task<bool> RegisterUserAsync(UserDto userDto)
//{
//    try
//    {
//        if (await IsEmailRegisteredAsync(userDto.Email))
//        {
//            Console.WriteLine("Email is already registered.");
//            return false;
//        }

//        var user = new User
//        {
//            Email = userDto.Email,
//            PasswordHash = BCrypt.Net.BCrypt.HashPassword(userDto.Password),
//            Role = userDto.Role,
//            EmployeeNumber = userDto.EmployeeNumber ?? string.Empty,
//            CreatedAt = DateTime.UtcNow,
//            FullName = userDto.FullName,
//            PhoneNumber = userDto.PhoneNumber
//        };

//        if (!await AddUserAsync(user))
//        {
//            return false;
//        }
//        return true;

//    }
//    catch (Exception ex) 
//    {
//        Console.WriteLine($"not my codes fault: {ex.Message}");
//        return false;
//    }
//}

