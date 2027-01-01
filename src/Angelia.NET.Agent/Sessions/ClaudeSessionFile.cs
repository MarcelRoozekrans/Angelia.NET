using System.Globalization;
using System.Text.Json;

namespace Angelia.NET.Agent.Sessions;

/// <summary>
/// The file that Claude Code keeps for each interactive session that got past its start dialogs. It is not documented,
/// so the agent takes only two things from it: that it is there, and the Remote Control link when it can be read.
/// </summary>
internal static class ClaudeSessionFile
{
    public static bool Exists(ClaudeProcess? claude) => claude is not null && File.Exists(PathOf(claude));

    /// <summary>The Remote Control link of the session, or null when it has none or it cannot be read.</summary>
    public static string? Link(ClaudeProcess? claude)
    {
        if (claude is null)
        {
            return null;
        }

        try
        {
            using var file = JsonDocument.Parse(File.ReadAllBytes(PathOf(claude)));
            return file.RootElement.ValueKind == JsonValueKind.Object
                && file.RootElement.TryGetProperty("bridgeSessionId", out var value)
                && value.ValueKind == JsonValueKind.String
                && value.GetString() is { Length: > 8 and <= 200 } id
                && id.StartsWith("session_", StringComparison.Ordinal)
                && id.All(static c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
                    ? "https://claude.ai/code/" + id
                    : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static string PathOf(ClaudeProcess claude) =>
        Path.Combine(claude.Folder, "sessions", string.Create(CultureInfo.InvariantCulture, $"{claude.Pid}.json"));
}
