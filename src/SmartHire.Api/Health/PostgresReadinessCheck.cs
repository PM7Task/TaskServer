using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Api.Health;

internal sealed class PostgresReadinessCheck(IServiceProvider services, IOptions<PostgresOptions> options) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(options.Value.ConnectionString))
        {
            return HealthCheckResult.Unhealthy("PostgreSQL has not been configured.");
        }

        // Health checks run in their own DI scope.
        var database = services.GetRequiredService<SmartHireDbContext>();
        if (!await database.Database.CanConnectAsync(cancellationToken))
        {
            return HealthCheckResult.Unhealthy("PostgreSQL is unreachable.");
        }

        var migrations = await database.Database.GetPendingMigrationsAsync(cancellationToken);
        if (migrations.Any())
        {
            return HealthCheckResult.Unhealthy("PostgreSQL has pending migrations.");
        }

        await database.Organizations.AnyAsync(cancellationToken);
        return HealthCheckResult.Healthy();
    }
}
