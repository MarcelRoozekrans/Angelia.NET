using System.Text.Json;

namespace Angelia.NET.Agent.Sessions;

/// <summary>An MCP server as <c>claude mcp list --json</c> shows it. See docs/agent-notes.md.</summary>
/// <param name="Name">Its name on this machine.</param>
/// <param name="State">Such as <c>connected</c> or <c>pending-approval</c>.</param>
/// <param name="Url">Its address, or null for one that runs on this machine and for a claude.ai connector.</param>
internal sealed record McpServer(string Name, string State, string? Url)
{
    private const string ConnectorPrefix = "claude.ai ";

    public bool IsConnected => string.Equals(State, "connected", StringComparison.Ordinal);

    public bool WaitsForApproval => string.Equals(State, "pending-approval", StringComparison.Ordinal);

    /// <summary>The name without what Claude Code puts before that of a claude.ai connector.</summary>
    public static string ShortName(string name) =>
        name.StartsWith(ConnectorPrefix, StringComparison.OrdinalIgnoreCase) ? name[ConnectorPrefix.Length..] : name;

    /// <summary>Reads one object per line. Null when a line is something else, because then it is not known what it says.</summary>
    public static IReadOnlyList<McpServer>? ParseAll(string output)
    {
        var servers = new List<McpServer>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                using var json = JsonDocument.Parse(line);
                if (json.RootElement.ValueKind != JsonValueKind.Object || Text(json.RootElement, "name") is not { } name || Text(json.RootElement, "state") is not { } state)
                {
                    return null;
                }

                servers.Add(new McpServer(name, state, Text(json.RootElement, "displayUrl")));
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException)
            {
                // Not JSON, or a text in it that is no text, such as half a surrogate pair.
                return null;
            }
        }

        return servers;
    }

    /// <summary>
    /// The address of the server in the lines of <c>claude mcp list</c>, <c>&lt;name&gt;: &lt;address&gt; - &lt;state&gt;</c>. It is
    /// the only place that shows the address of a connector. Null when there is none, or more than one.
    /// </summary>
    public string? FindUrl(string list)
    {
        var start = Name + ": ";
        var lines = list.Split('\n').Where(l => l.StartsWith(start, StringComparison.Ordinal)).ToArray();
        return lines is [var line] ? line[start.Length..].Split(' ')[0] : null;
    }

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
