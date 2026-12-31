using System.Security.Cryptography;
using System.Text;
using Angelia.NET.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using Xunit;

namespace Angelia.NET.IntegrationTests;

/// <summary>
/// Hosts the server in-process on a fresh PostgreSQL database of its own, with both the shared
/// secret and OAuth configured; <see cref="Identity"/> is the authorization server.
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

    /// <summary>The shared secret this host is configured with.</summary>
    public string Secret { get; } = "test-secret-" + Guid.NewGuid().ToString("N");

    /// <summary>Two keys for the inbox (<see cref="KeySubject"/>, <see cref="KeyInbox"/>), as while a key is replaced.</summary>
    public string InboxKey { get; } = "test-key-" + Guid.NewGuid().ToString("N");

    /// <inheritdoc cref="InboxKey"/>
    public string NextInboxKey { get; } = "test-key-" + Guid.NewGuid().ToString("N");

    public string KeySubject { get; } = "user-" + Guid.NewGuid().ToString("N");

    public string KeyInbox { get; } = "inbox-" + Guid.NewGuid().ToString("N");

    /// <summary>Whether the host has <c>Angelia:Spawn:AllowedClients</c>, with <see cref="TestIdentityProvider.HubClient"/>.</summary>
    protected virtual bool AllowHubClient => true;

    /// <summary>The machine that <see cref="WorkerKey"/> belongs to.</summary>
    public const string Machine = "machine-one";

    /// <summary>The machine that <see cref="OtherWorkerKey"/> belongs to.</summary>
    public const string OtherMachine = "machine-two";

    /// <summary>The key of the agent on <see cref="Machine"/>.</summary>
    public string WorkerKey { get; } = "test-worker-" + Guid.NewGuid().ToString("N");

    /// <summary>The key of the agent on <see cref="OtherMachine"/>.</summary>
    public string OtherWorkerKey { get; } = "test-worker-" + Guid.NewGuid().ToString("N");

    /// <summary>The in-memory authorization server whose tokens this host accepts.</summary>
    public TestIdentityProvider Identity { get; } = new();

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
        Identity.Dispose();
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Postgres", ConnectionString);
        builder.UseSetting(SharedSecret.ConfigurationKey, Secret);
        UseInboxKey(builder, 0, InboxKey);
        UseInboxKey(builder, 1, NextInboxKey);
        builder.UseSetting(OAuthOptions.AuthorityKey, TestIdentityProvider.Authority);
        builder.UseSetting(OAuthOptions.ResourceKey, TestIdentityProvider.Resource);
        builder.UseSetting(OAuthOptions.RequiredGroupKey, TestIdentityProvider.Group);
        UseWorker(builder, 0, Machine, WorkerKey);
        UseWorker(builder, 1, OtherMachine, OtherWorkerKey);
        if (AllowHubClient)
        {
            builder.UseSetting(SpawnClients.ConfigurationKey + ":0", TestIdentityProvider.HubClient);
        }

        builder.ConfigureServices(services =>
        {
            services.AddSingleton<ILoggerProvider>(Logs);

            // The signing keys come from the in-memory authorization server.
            services.AddHttpClient(SigningKeys.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Identity.Handler);
        });
    }

    private void UseInboxKey(IWebHostBuilder builder, int index, string key)
    {
        builder.UseSetting($"{InboxKeys.ConfigurationKey}:{index}:Sha256", HashOf(key));
        builder.UseSetting($"{InboxKeys.ConfigurationKey}:{index}:Subject", KeySubject);
        builder.UseSetting($"{InboxKeys.ConfigurationKey}:{index}:Name", KeyInbox);
    }

    private static void UseWorker(IWebHostBuilder builder, int index, string machine, string key)
    {
        builder.UseSetting($"{WorkerKeys.ConfigurationKey}:{index}:Name", machine);
        builder.UseSetting($"{WorkerKeys.ConfigurationKey}:{index}:Sha256", HashOf(key));
    }

    /// <summary>The hash of <paramref name="key"/> as the configuration holds it.</summary>
    public static string HashOf(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    /// <summary>Connects to <c>/mcp</c> as a hub: with a token of the client that may start sessions.</summary>
    public Task<McpClient> ConnectHubAsync(string subject, CancellationToken cancellationToken) =>
        ConnectAsync("/mcp", Identity.CreateHubToken(subject), cancellationToken);

    /// <summary>Connects to <c>/mcp</c> with the secret as a bearer header.</summary>
    public Task<McpClient> ConnectAsync(CancellationToken cancellationToken = default) =>
        ConnectAsync("/mcp", Secret, cancellationToken);

    /// <summary>Connects to <paramref name="path"/>, with a bearer header when <paramref name="bearer"/> is given.</summary>
    public async Task<McpClient> ConnectAsync(string path, string? bearer, CancellationToken cancellationToken = default)
    {
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        if (bearer is not null)
        {
            headers["Authorization"] = "Bearer " + bearer;
        }

        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(Server.BaseAddress, path),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = headers,
            },
            CreateClient(),
            ownsHttpClient: true);
        return await McpClient.CreateAsync(transport, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
