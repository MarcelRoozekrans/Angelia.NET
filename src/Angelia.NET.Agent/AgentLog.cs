using Microsoft.Extensions.Logging;

namespace Angelia.NET.Agent;

/// <summary>Source-generated log messages of the agent. None of them carries the worker key or text of a hub.</summary>
internal static partial class AgentLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "The agent {Version} for {Machine} reports to {Server}")]
    public static partial void Started(ILogger logger, string version, string machine, Uri server);

    [LoggerMessage(Level = LogLevel.Information, Message = "{What} works")]
    public static partial void Works(ILogger logger, string what);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{What} fails, and the agent tries again: {Problem}")]
    public static partial void Fails(ILogger logger, string what, string problem);

    [LoggerMessage(Level = LogLevel.Information, Message = "Session {Id} runs")]
    public static partial void SessionStarted(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Information, Message = "Session {Id} was there before the agent started, and is taken over")]
    public static partial void SessionTakenOver(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Information, Message = "Session {Id} is no longer on this machine")]
    public static partial void SessionGone(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Information, Message = "Session {Id} posted its result longer ago than the time-out, and is being stopped")]
    public static partial void SessionTimedOut(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Error, Message = "The server refuses the report of session {Id}, and it is not sent again: {Problem}")]
    public static partial void ReportRefused(ILogger logger, string id, string problem);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Session {Id} failed: {Error}")]
    public static partial void SessionFailed(ILogger logger, string id, string error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Session {Id} is stopped")]
    public static partial void SessionStopped(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The worktree of session {Id} stays, because it has changes, a file whose changes git does not look at, a commit that is on no branch, submodules, a worktree inside it, an unfinished rebase, a lock or a process that cannot be ended, or because that is not certain: {Path}")]
    public static partial void WorktreeKept(ILogger logger, string id, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "It cannot be written down that the worktree of session {Id} stays: {Error}")]
    public static partial void WorktreeNotMarked(ILogger logger, string id, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "git has no whole log of HEAD in the worktree of session {Id}, so it cannot tell whether a commit would be lost. Is core.logAllRefUpdates off in the clone, does the clone keep its refs in the format reftable, or did git clean up in the meantime?")]
    public static partial void WorktreeWithoutLog(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The worktree of session {Id} holds nothing and cannot be removed completely: {Error}")]
    public static partial void WorktreeNotRemoved(ILogger logger, string id, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Session {Id}: git {Command} failed: {Error}")]
    public static partial void GitFailed(ILogger logger, string id, string command, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A check was not answered: {Problem}")]
    public static partial void CheckNotAnswered(ILogger logger, string problem);

    [LoggerMessage(Level = LogLevel.Error, Message = "Session {Id} has a process that cannot be ended")]
    public static partial void SessionNotStopped(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The server sent a request with an id that is not valid; it is skipped")]
    public static partial void InvalidId(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The server does not know session {Id}")]
    public static partial void UnknownSession(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Error, Message = "The request {Id} could not be handled")]
    public static partial void RequestFailed(ILogger logger, string id, Exception exception);
}
