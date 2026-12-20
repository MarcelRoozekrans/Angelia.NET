using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Angelia.NET.IntegrationTests;

/// <summary>Calls a tool and reads its JSON text result.</summary>
internal static class ToolCalls
{
    public static async Task<CallToolResult> CallAsync(
        this McpClient client, string tool, Dictionary<string, object?> arguments, CancellationToken ct) =>
        await client.CallToolAsync(tool, arguments, cancellationToken: ct);

    public static async Task<JsonElement> CallJsonAsync(
        this McpClient client, string tool, Dictionary<string, object?> arguments, CancellationToken ct)
    {
        var result = await client.CallAsync(tool, arguments, ct);
        if (result.IsError == true)
        {
            throw new InvalidOperationException($"{tool} returned a tool error: {result.Text()}");
        }

        return JsonElement.Parse(result.Text());
    }

    public static string Text(this CallToolResult result) =>
        string.Concat(result.Content.OfType<TextContentBlock>().Select(b => b.Text));

    public static async Task<long> PostAsync(this McpClient client, string channel, string from, string body, CancellationToken ct) =>
        (await client.CallJsonAsync("post", new(StringComparer.Ordinal) { ["channel"] = channel, ["from"] = from, ["body"] = body }, ct))
            .GetProperty("id").GetInt64();

    public static async Task<IReadOnlyList<JsonElement>> ReadAsync(
        this McpClient client, string channel, long afterId, int? limit, CancellationToken ct)
    {
        var arguments = new Dictionary<string, object?>(StringComparer.Ordinal) { ["channel"] = channel, ["after_id"] = afterId };
        if (limit is not null)
        {
            arguments["limit"] = limit;
        }

        var json = await client.CallJsonAsync("read", arguments, ct);
        return [.. json.GetProperty("messages").EnumerateArray()];
    }
}
