using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace SmartHire.Infrastructure.Persistence;

public static class PostgresConfiguration
{
    public static IServiceCollection AddSmartHirePostgres(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<PostgresOptions>()
            .Configure(options => options.ConnectionString = configuration.GetConnectionString("Postgres"))
            .Validate(options => IsConnectionStringValid(options.ConnectionString),
                "ConnectionStrings:Postgres must set a host, database and username.")
            .ValidateOnStart();

        return services.AddDbContext<SmartHireDbContext>((provider, options) =>
        {
            var connectionString = provider.GetRequiredService<IOptions<PostgresOptions>>().Value.ConnectionString;
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException("ConnectionStrings:Postgres is required for persistence.");
            }

            options.UseNpgsql(connectionString);
        });
    }

    private static bool IsConnectionStringValid(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return true;
        }

        try
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString);
            return !string.IsNullOrWhiteSpace(builder.Host)
                && !string.IsNullOrWhiteSpace(builder.Database)
                && !string.IsNullOrWhiteSpace(builder.Username);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}

public sealed class PostgresOptions
{
    public string? ConnectionString { get; set; }
}
