using Npgsql;

namespace Angelia.NET.IntegrationTests;

/// <summary>
/// A database of its own on the PostgreSQL server named by <c>ANGELIA_TEST_POSTGRES</c>, created
/// for one test fixture and dropped afterwards. The tests never fall back to a fake store.
/// </summary>
public sealed class TestDatabase : IAsyncDisposable
{
    public const string EnvironmentVariable = "ANGELIA_TEST_POSTGRES";

    private readonly string _adminConnectionString;
    private readonly string _name;

    private TestDatabase(string adminConnectionString, string name, string connectionString)
    {
        _adminConnectionString = adminConnectionString;
        _name = name;
        ConnectionString = connectionString;
    }

    public string ConnectionString { get; }

    public static async Task<TestDatabase> CreateAsync()
    {
        var admin = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (string.IsNullOrWhiteSpace(admin))
        {
            throw new InvalidOperationException(
                $"Set {EnvironmentVariable} to a PostgreSQL connection string. Locally, for example: " +
                "docker run -d -e POSTGRES_USER=angelia -e POSTGRES_PASSWORD=angelia -p 55432:5432 postgres:19, then " +
                $"{EnvironmentVariable}=\"Host=localhost;Port=55432;Username=angelia;Password=angelia;Database=angelia\"");
        }

        var name = "angelia_test_" + Guid.NewGuid().ToString("N");
        await using (var connection = new NpgsqlConnection(admin))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE {name}", connection);
            await command.ExecuteNonQueryAsync();
        }

        var builder = new NpgsqlConnectionStringBuilder(admin) { Database = name };
        return new TestDatabase(admin, name, builder.ConnectionString);
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS {_name} WITH (FORCE)", connection);
        await command.ExecuteNonQueryAsync();
    }
}
