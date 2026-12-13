using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace NexusEcom.Data.Context
{
    /// <summary>
    /// Used only by 'dotnet ef migrations add'. It never connects anywhere; the real connection
    /// string comes from configuration at runtime.
    /// </summary>
    public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext(string[] args)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql("Host=design-time-only")
                .Options;
            return new AppDbContext(options);
        }
    }
}
