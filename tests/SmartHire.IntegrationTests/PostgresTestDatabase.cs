using Npgsql;
using Testcontainers.PostgreSql;

namespace SmartHire.IntegrationTests;

internal sealed class PostgresTestDatabase : IAsyncDisposable
{
    private readonly PostgreSqlContainer? container;
    private readonly NpgsqlConnectionStringBuilder? administration;
    private readonly string? databaseName;

    private PostgresTestDatabase(string connectionString, PostgreSqlContainer? container = null,
        NpgsqlConnectionStringBuilder? administration = null, string? databaseName = null)
    {
        ConnectionString = connectionString;
        this.container = container;
        this.administration = administration;
        this.databaseName = databaseName;
    }

    public string ConnectionString { get; }

    public static bool IsAvailable =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SMARTHIRE_TEST_POSTGRES"))
        || string.Equals(Environment.GetEnvironmentVariable("SMARTHIRE_TEST_CONTAINERS"), "1", StringComparison.Ordinal);

    public static async Task<PostgresTestDatabase> StartAsync(CancellationToken cancellationToken)
    {
        var externalConnection = Environment.GetEnvironmentVariable("SMARTHIRE_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(externalConnection))
        {
            var container = new PostgreSqlBuilder("postgres:17.12-alpine").Build();
            try
            {
                await container.StartAsync(cancellationToken);
                return new PostgresTestDatabase(container.GetConnectionString(), container);
            }
            catch
            {
                await container.DisposeAsync();
                throw;
            }
        }

        var administration = new NpgsqlConnectionStringBuilder(externalConnection);
        if (administration.Host is not ("127.0.0.1" or "::1" or "localhost"))
        {
            throw new InvalidOperationException("The test database server must listen on loopback.");
        }

        var databaseName = $"smarthire_test_{Guid.NewGuid():N}";
        await using var connection = new NpgsqlConnection(administration.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        // The identifier consists of a fixed prefix and GUID hex digits.
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", connection);
        await create.ExecuteNonQueryAsync(cancellationToken);

        var testConnection = new NpgsqlConnectionStringBuilder(administration.ConnectionString)
        {
            Database = databaseName,
            Pooling = false
        };
        return new PostgresTestDatabase(testConnection.ConnectionString, administration: administration, databaseName: databaseName);
    }

    public async ValueTask DisposeAsync()
    {
        if (container is not null)
        {
            await container.DisposeAsync();
        }
        else if (administration is not null && databaseName is not null)
        {
            await using var connection = new NpgsqlConnection(administration.ConnectionString);
            await connection.OpenAsync();
            await using var drop = new NpgsqlCommand($"DROP DATABASE \"{databaseName}\" WITH (FORCE)", connection);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
