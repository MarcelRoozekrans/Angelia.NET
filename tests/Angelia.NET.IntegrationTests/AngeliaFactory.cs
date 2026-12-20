using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using ModelContextProtocol.Client;

namespace Angelia.NET.IntegrationTests;

/// <summary>
/// Hosts the server in-process. <see cref="ConnectAsync"/> opens an MCP client over
/// Streamable HTTP against <c>/mcp</c>, through the in-memory test server.
/// </summary>
public class AngeliaFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Testing");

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
