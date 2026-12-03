using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace SmartHire.Infrastructure.Persistence;

public sealed class SmartHireDesignTimeDbContextFactory : IDesignTimeDbContextFactory<SmartHireDbContext>
{
    public SmartHireDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Postgres");
        var options = new DbContextOptionsBuilder<SmartHireDbContext>();

        // Without deployment configuration the tool can generate migrations but cannot connect.
        options.UseNpgsql(string.IsNullOrWhiteSpace(connectionString)
            ? "Host=127.0.0.1;Port=1;Database=smarthire;Username=smarthire;Timeout=1"
            : connectionString);
        return new SmartHireDbContext(options.Options);
    }
}
