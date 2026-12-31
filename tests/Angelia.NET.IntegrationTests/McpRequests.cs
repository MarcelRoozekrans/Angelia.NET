using System.Net.Http.Headers;
using System.Text;

namespace Angelia.NET.IntegrationTests;

/// <summary>Raw MCP requests, for tests that check status codes and headers rather than results.</summary>
internal static class McpRequests
{
    private const string Initialize =
        """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""";

    /// <summary>Sends an MCP <c>initialize</c> to <paramref name="path"/>, with a bearer header when <paramref name="bearer"/> is given.</summary>
    public static Task<HttpResponseMessage> SendInitializeAsync(this HttpClient http, string path, string? bearer) =>
        http.SendMcpAsync(path, bearer, Initialize);

    /// <summary>Sends a <c>tools/call</c> without arguments for <paramref name="tool"/> to <c>/mcp</c>.</summary>
    public static Task<HttpResponseMessage> SendToolCallAsync(this HttpClient http, string tool, string bearer) =>
        http.SendMcpAsync("/mcp", bearer, $$$$"""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"{{{{tool}}}}","arguments":{}}}""");

    private static async Task<HttpResponseMessage> SendMcpAsync(this HttpClient http, string path, string? bearer, string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative))
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        return await http.SendAsync(request);
    }
}
