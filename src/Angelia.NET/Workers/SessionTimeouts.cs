namespace Angelia.NET.Workers;

/// <summary>How long the tools for sessions wait. A type of its own, so a test does not have to wait as long.</summary>
/// <param name="Answer">
/// How long a tool call waits for the agent. A session starts in a few seconds, and the default stays under the timeouts
/// that MCP clients put on a call.
/// </param>
public sealed record SessionTimeouts(TimeSpan Answer)
{
    public static readonly SessionTimeouts Default = new(TimeSpan.FromSeconds(30));
}
