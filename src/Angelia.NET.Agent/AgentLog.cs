using Microsoft.Extensions.Logging;

namespace Angelia.NET.Agent;

/// <summary>Source-generated log messages of the agent. None of them carries the worker key or text of a hub.</summary>
internal static partial class AgentLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "The agent for {Machine} reports to {Server}")]
    public static partial void Started(ILogger logger, string machine, Uri server);

    [LoggerMessage(Level = LogLevel.Information, Message = "{What} works")]
    public static partial void Works(ILogger logger, string what);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{What} fails, and the agent tries again: {Problem}")]
    public static partial void Fails(ILogger logger, string what, string problem);

    [LoggerMessage(Level = LogLevel.Information, Message = "Session {Id} runs in the folder {Folder}")]
    public static partial void SessionStarted(ILogger logger, string id, string folder);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Session {Id} failed: {Error}")]
    public static partial void SessionFailed(ILogger logger, string id, string error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Session {Id} is stopped")]
    public static partial void SessionStopped(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Error, Message = "Session {Id} has a process that cannot be ended")]
    public static partial void SessionNotStopped(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The server sent a request with an id that is not valid; it is skipped")]
    public static partial void InvalidId(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The server does not know session {Id}")]
    public static partial void UnknownSession(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Error, Message = "Session {Id}: the request could not be handled")]
    public static partial void RequestFailed(ILogger logger, string id, Exception exception);
}
