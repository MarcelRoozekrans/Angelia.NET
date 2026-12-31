using Microsoft.Extensions.Logging;

namespace Angelia.NET.Agent;

/// <summary>Source-generated log messages of the agent. None of them carries the worker key or text of a hub.</summary>
internal static partial class AgentLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "The agent for {Machine} reports to {Server}")]
    public static partial void Started(ILogger logger, string machine, Uri server);

    [LoggerMessage(Level = LogLevel.Information, Message = "Connected")]
    public static partial void Connected(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Not connected, and trying again: {Problem}")]
    public static partial void NotConnected(ILogger logger, string problem);
}
