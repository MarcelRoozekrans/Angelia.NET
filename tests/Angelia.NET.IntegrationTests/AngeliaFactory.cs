using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using Xunit;

namespace Angelia.NET.IntegrationTests;

/// <summary>
/// Hosts the server in-process on a fresh PostgreSQL database of its own.
/// <see cref="ConnectAsync()"/> opens an MCP client over Streamable HTTP against <c>/mcp</c>,
/// through the in-memory test server.
/// </summary>
public class AngeliaFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private TestDatabase? _database;
    private string? _connectionString;

    public AngeliaFactory()
    {
    }

    /// <summary>A host on an existing database, such as a second host after a restart.</summary>
    internal AngeliaFactory(string connectionString) => _connectionString = connectionString;

    /// <summary>Every log entry the host wrote, for tests that check what reaches the log.</summary>
    public CapturedLogs Logs { get; } = new();

    /// <summary>The connection string of this fixture's database.</summary>
    public string ConnectionString =>
        _connectionString ?? throw new InvalidOperationException("The test database is not created yet.");

    public async Task InitializeAsync()
    {
        if (_connectionString is null)
        {
            _database = await TestDatabase.CreateAsync();
            _connectionString = _database.ConnectionString;
        }
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Postgres", ConnectionString);
        builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(Logs));
    }

    public Task<McpClient> ConnectAsync(CancellationToken cancellationToken = default) =>
        ConnectAsync("/mcp", cancellationToken);

    public async Task<McpClient> ConnectAsync(string path, CancellationToken cancellationToken = default)
    {
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(Server.BaseAddress, path),
                TransportMode = HttpTransportMode.StreamableHttp,
            },
            CreateClient(),
            ownsHttpClient: true);
        return await McpClient.CreateAsync(transport, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
