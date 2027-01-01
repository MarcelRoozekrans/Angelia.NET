using ModelContextProtocol;
using Xunit;

namespace Angelia.NET.IntegrationTests.Mcp;

public sealed class McpEndpointTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    [Fact]
    public async Task Initialize_and_tools_list_answer_over_streamable_http()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;

        await using var client = await factory.ConnectAsync(ct);
        var tools = await client.ListToolsAsync(cancellationToken: ct);

        Assert.Equal("Angelia.NET", client.ServerInfo?.Name);
        Assert.NotNull(client.ServerCapabilities.Tools);
        Assert.Equal(["ack", "check_session", "inbox", "list_channels", "list_machines", "list_sessions", "post", "read", "send", "spawn_session", "stop_session", "wait"], tools.Select(t => t.Name).Order(StringComparer.Ordinal).ToList());
    }

    [Fact]
    public async Task Calling_an_unknown_tool_is_a_protocol_error()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;

        await using var client = await factory.ConnectAsync(ct);

        var error = await Assert.ThrowsAsync<McpProtocolException>(
            async () => await client.CallToolAsync("no_such_tool", cancellationToken: ct));
        Assert.Equal(McpErrorCode.InvalidParams, error.ErrorCode);
    }
}
