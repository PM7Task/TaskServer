using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace SmartHire.IntegrationTests;

public sealed class PostgresMigrationTests
{
    public static bool DatabaseAvailable =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SMARTHIRE_TEST_POSTGRES"))
        || string.Equals(Environment.GetEnvironmentVariable("SMARTHIRE_TEST_CONTAINERS"), "1", StringComparison.Ordinal);

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or an empty smarthire_test_* PostgreSQL database.")]
    public async Task MigrationChangesReadinessAndEnforcesOptimisticConcurrency()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var externalConnection = Environment.GetEnvironmentVariable("SMARTHIRE_TEST_POSTGRES");
        await using var container = string.IsNullOrWhiteSpace(externalConnection)
            ? new PostgreSqlBuilder("postgres:17.12-alpine").Build()
            : null;

        if (container is not null)
        {
            await container.StartAsync(cancellation);
        }
        else
        {
            var databaseName = new NpgsqlConnectionStringBuilder(externalConnection).Database;
            Assert.StartsWith("smarthire_test_", databaseName, StringComparison.Ordinal);
        }

        var connectionString = container is null ? externalConnection! : container.GetConnectionString();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = application.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:Postgres"] = connectionString })));
        using var client = factory.CreateClient();

        using var unready = await client.GetAsync("/health/ready", cancellation);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unready.StatusCode);

        await using var firstScope = factory.Services.CreateAsyncScope();
        var database = firstScope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        Assert.Empty(await database.Database.GetAppliedMigrationsAsync(cancellation));
        await database.Database.MigrateAsync(cancellation);
        Assert.Empty(await database.Database.GetPendingMigrationsAsync(cancellation));

        using var ready = await client.GetAsync("/health/ready", cancellation);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);

        var organizationId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        database.Organizations.Add(new Organization(organizationId, "Synthetic Organization", now));
        await database.SaveChangesAsync(cancellation);
        database.ChangeTracker.Clear();

        await using var secondScope = factory.Services.CreateAsyncScope();
        var staleDatabase = secondScope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var current = await database.Organizations.SingleAsync(organization => organization.Id == organizationId, cancellation);
        var stale = await staleDatabase.Organizations.SingleAsync(organization => organization.Id == organizationId, cancellation);
        current.Rename("Updated Organization", now.AddMinutes(1));
        stale.Rename("Stale Organization", now.AddMinutes(1));

        await database.SaveChangesAsync(cancellation);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => staleDatabase.SaveChangesAsync(cancellation));
        Assert.Equal(2, current.Version);
    }
}
