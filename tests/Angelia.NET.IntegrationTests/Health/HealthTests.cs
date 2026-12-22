using System.Net;
using Npgsql;
using Xunit;

namespace Angelia.NET.IntegrationTests.Health;

/// <summary>
/// <c>/healthz</c> is liveness: it answers while the process runs. <c>/readyz</c> is readiness:
/// it also checks that PostgreSQL answers. Both are open, so a proxy or orchestrator needs no
/// secret, and neither returns more than the status.
/// </summary>
public sealed class HealthTests
{
    [Fact]
    public Task Both_are_healthy_without_the_secret_while_the_database_answers() => WithHostAsync(async factory =>
    {
        using var http = factory.CreateClient();

        var live = await GetAsync(http, "/healthz");
        var ready = await GetAsync(http, "/readyz");

        Assert.Equal((HttpStatusCode.OK, "Healthy"), live);
        Assert.Equal((HttpStatusCode.OK, "Healthy"), ready);
    });

    [Fact]
    public Task Readiness_fails_without_detail_when_the_database_is_gone_while_liveness_stays_up() => WithHostAsync(async factory =>
    {
        using var http = factory.CreateClient();
        Assert.Equal((HttpStatusCode.OK, "Healthy"), await GetAsync(http, "/readyz"));

        await DropDatabaseAsync(factory.ConnectionString);

        var ready = await GetAsync(http, "/readyz");
        var live = await GetAsync(http, "/healthz");

        // Only the status: no exception, host or database name reaches the response.
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "Unhealthy"), ready);
        Assert.Equal((HttpStatusCode.OK, "Healthy"), live);
    });

    // A host of its own per test, because the readiness test drops the host's database. The host and
    // its database go away even when an assertion fails.
    private static async Task WithHostAsync(Func<AngeliaFactory, Task> test)
    {
        var factory = new AngeliaFactory();
        IAsyncLifetime lifetime = factory;
        try
        {
            await lifetime.InitializeAsync();
            await test(factory);
        }
        finally
        {
            await lifetime.DisposeAsync();
        }
    }

    private static async Task<(HttpStatusCode Status, string Body)> GetAsync(HttpClient http, string path)
    {
        using var response = await http.GetAsync(new Uri(path, UriKind.Relative));
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task DropDatabaseAsync(string connectionString)
    {
        var name = new NpgsqlConnectionStringBuilder(connectionString).Database;
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable(TestDatabase.EnvironmentVariable));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS {name} WITH (FORCE)", connection);
        await command.ExecuteNonQueryAsync();
    }
}
