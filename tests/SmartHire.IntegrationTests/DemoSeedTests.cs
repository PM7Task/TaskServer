using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SmartHire.Domain.Identity;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using Xunit;

namespace SmartHire.IntegrationTests;

public sealed class DemoSeedTests
{
    public static bool DatabaseAvailable => PostgresTestDatabase.IsAvailable;

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable local PostgreSQL instance.")]
    public async Task SeedIsIdempotentAndStoresStaffRolesOnlyWithinTheirOrganization()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var password = $"Aa1!{Convert.ToHexString(RandomNumberGenerator.GetBytes(20))}";
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = application.WithWebHostBuilder(builder => builder.UseEnvironment("Testing")
            .ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:Postgres"] = postgres.ConnectionString })));

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var database = services.GetRequiredService<SmartHireDbContext>();
            await database.Database.MigrateAsync(cancellation);
            Assert.Empty(await database.Users.ToArrayAsync(cancellation));
            var seeder = services.GetRequiredService<DemoDataSeeder>();

            await Assert.ThrowsAsync<InvalidOperationException>(() => seeder.SeedAsync("too-short", cancellation));
            database.ChangeTracker.Clear();
            Assert.Empty(await database.Organizations.ToArrayAsync(cancellation));
            Assert.Empty(await database.Users.ToArrayAsync(cancellation));
        }

        await Task.WhenAll(RunSeed(), RunSeed());
        await RunSeed();

        await using var verification = factory.Services.CreateAsyncScope();
        var read = verification.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        Assert.Equal(2, await read.Organizations.CountAsync(cancellation));
        Assert.Equal(6, await read.Users.CountAsync(cancellation));
        var memberships = await read.Memberships.ToArrayAsync(cancellation);
        Assert.Equal(5, memberships.Length);
        Assert.Equal(2, memberships.Select(membership => membership.OrganizationId).Distinct().Count());
        Assert.Equal(4, memberships.Select(membership => membership.Role).Distinct().Count());
        Assert.Equal(2, memberships.Count(membership => membership.Role == UserRole.Hr));
        Assert.Equal(2, memberships.Where(membership => membership.Role == UserRole.Hr)
            .Select(membership => membership.OrganizationId).Distinct().Count());

        var candidate = await read.Users.SingleAsync(user => user.IsCandidate, cancellation);
        Assert.DoesNotContain(memberships, membership => membership.UserId == candidate.Id);
        var userManager = verification.ServiceProvider.GetRequiredService<UserManager<SmartHireUser>>();
        Assert.True(await userManager.CheckPasswordAsync(candidate, password));
        Assert.NotEqual(password, candidate.PasswordHash);

        async Task RunSeed()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var seeder = scope.ServiceProvider.GetRequiredService<DemoDataSeeder>();
            await seeder.SeedAsync(password, cancellation);
        }
    }

    [Fact]
    public async Task ProductionRejectsExplicitSeedBeforeOpeningPostgres()
    {
        await using var application = new WebApplicationFactory<Program>();
        await using var production = application.WithWebHostBuilder(builder => builder.UseEnvironment("Production")
            .ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Postgres"] = "Host=127.0.0.1;Port=1;Database=smarthire;Username=smarthire;Timeout=1"
                })));
        await using var scope = production.Services.CreateAsyncScope();
        var seeder = scope.ServiceProvider.GetRequiredService<DemoDataSeeder>();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            seeder.SeedAsync(null, TestContext.Current.CancellationToken));
        Assert.Contains("Development or Testing", error.Message);
    }
}
