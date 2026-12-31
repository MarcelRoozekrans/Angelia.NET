using System.Collections.Concurrent;
using Angelia.NET.Agent.Configuration;
using Angelia.NET.Agent.Server;
using Microsoft.Extensions.Logging;
using ZeroAlloc.Results;

namespace Angelia.NET.Agent.Sessions;

/// <summary>
/// Starts and stops sessions, within the limits of this machine's config. What a hub asks is checked here again, because
/// the config is the boundary of this machine and not the server.
/// </summary>
internal sealed class SessionManager(
    AgentSettings settings, SessionTimings timings, Tmux tmux, FolderTrust trust, ClaudeSessionFile files, ILogger<SessionManager> logger)
{
    private const int MaxIdLength = 64;

    private readonly ConcurrentDictionary<string, AgentSession> _sessions = new(StringComparer.Ordinal);
    private readonly Lock _adding = new();

    /// <summary>The sessions that run, and those that ended and whose end is not reported yet.</summary>
    public ICollection<AgentSession> Sessions => _sessions.Values;

    /// <summary>Starts a session, and returns when it runs or has failed. Its <see cref="AgentSession.State"/> says which.</summary>
    public async Task StartAsync(SpawnRequest request, CancellationToken ct)
    {
        if (!IsId(request.Id))
        {
            AgentLog.InvalidId(logger);
            return;
        }

        if (Add(request.Id) is not { } session)
        {
            return;
        }

        var error = await TryStartAsync(session, request, ct).ConfigureAwait(false);
        if (session.Stopping)
        {
            // The stop says how it ended.
            return;
        }

        if (error is not null)
        {
            // Whatever did start must not stay behind.
            if (session.Pid != 0)
            {
                await SessionProcesses.EndAsync(session.Id, session.Pid, ct).ConfigureAwait(false);
                await tmux.CloseAsync(session.Id, ct).ConfigureAwait(false);
            }

            Fail(session, error);
            return;
        }

        session.State = new SessionReport(SessionStatus.Running, files.Link(tmux.ClaudePid(session.Id)));
        AgentLog.SessionStarted(logger, session.Id, request.Folder);
    }

    /// <summary>
    /// Stops a session: ends every process of it and closes its window. An id that this machine has no process for is
    /// simply gone, so it is reported as stopped.
    /// </summary>
    public async Task StopAsync(string id, CancellationToken ct)
    {
        if (!IsId(id))
        {
            AgentLog.InvalidId(logger);
            return;
        }

        var session = _sessions.GetOrAdd(id, static i => new AgentSession(i));
        await session.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (session.HasEnded)
            {
                return;
            }

            session.Stopping = true;
            if (await SessionProcesses.EndAsync(id, session.Pid, ct).ConfigureAwait(false))
            {
                await tmux.CloseAsync(id, ct).ConfigureAwait(false);
                session.State = session.State with { Status = SessionStatus.Stopped };
                AgentLog.SessionStopped(logger, id);
            }
            else
            {
                AgentLog.SessionNotStopped(logger, id);
            }
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <summary>Marks a session that was still starting as failed, after an error that the agent did not expect.</summary>
    public void FailUnexpectedly(string id)
    {
        if (_sessions.TryGetValue(id, out var session) && string.Equals(session.State.Status, SessionStatus.Starting, StringComparison.Ordinal))
        {
            Fail(session, "The agent could not start the session. Its log on the machine says why.");
        }
    }

    /// <summary>Forgets a session that ended and whose end the server knows.</summary>
    public void Forget(AgentSession session)
    {
        if (_sessions.TryRemove(session.Id, out _))
        {
            session.Dispose();
        }
    }

    /// <summary>The ids of the server are letters and digits. The id becomes a name in tmux and a file name.</summary>
    private static bool IsId(string id) => id.Length is > 0 and <= MaxIdLength && id.All(char.IsAsciiLetterOrDigit);

    private AgentSession? Add(string id)
    {
        AgentSession session;
        lock (_adding)
        {
            var running = _sessions.Values.Count(static s => !s.HasEnded);
            session = new AgentSession(id);
            if (!_sessions.TryAdd(id, session))
            {
                session.Dispose();
                return null;
            }

            if (running < settings.MaxSessions)
            {
                return session;
            }
        }

        Fail(session, $"This machine is at its maximum of {settings.MaxSessions} sessions.");
        return null;
    }

    /// <summary>Starts the session and waits until it is ready. Returns what went wrong, or null.</summary>
    private async Task<string?> TryStartAsync(AgentSession session, SpawnRequest request, CancellationToken ct)
    {
        var launch = Prepare(request);
        if (!launch.IsSuccess)
        {
            return launch.Error;
        }

        await session.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (session.Stopping)
            {
                return null;
            }

            var pid = await tmux.StartAsync(session.Id, launch.Value, ct).ConfigureAwait(false);
            if (!pid.IsSuccess)
            {
                return "The session could not be started in tmux: " + pid.Error;
            }

            session.Pid = pid.Value;
            await SessionProcesses.WaitUntilMarkedAsync(session.Pid, session.Id, ct).ConfigureAwait(false);
        }
        finally
        {
            session.Gate.Release();
        }

        return await WaitUntilReadyAsync(session, ct).ConfigureAwait(false);
    }

    private Result<LaunchFile, string> Prepare(SpawnRequest request)
    {
        if (!settings.Folders.TryGetValue(request.Folder, out var configured))
        {
            return Result<LaunchFile, string>.Failure($"This machine has no folder '{request.Folder}'.");
        }

        // Claude Code sees the folder without symbolic links, so that is the one that must be trusted.
        if (Native.RealPath(configured) is not { } folder || !Directory.Exists(folder))
        {
            return Result<LaunchFile, string>.Failure($"The folder '{request.Folder}' does not exist any more.");
        }

        if (!trust.IsAccepted(folder))
        {
            return Result<LaunchFile, string>.Failure(
                $"The trust of the folder '{request.Folder}' is not accepted on this machine. Start claude in it once and accept the trust dialog.");
        }

        var arguments = ClaudeCommand.Arguments(request, settings.PermissionMode);
        return arguments.IsSuccess
            ? Result<LaunchFile, string>.Success(new LaunchFile(settings.Claude, folder, arguments.Value))
            : Result<LaunchFile, string>.Failure(arguments.Error);
    }

    /// <summary>
    /// Waits for the file that Claude Code makes once it is past its start dialogs. A session that hangs in one, such as
    /// the question about a new MCP server, is ended: nobody is there to answer it.
    /// </summary>
    private async Task<string?> WaitUntilReadyAsync(AgentSession session, CancellationToken ct)
    {
        for (var waited = TimeSpan.Zero; waited < timings.Start; waited += timings.Poll)
        {
            if (!SessionProcesses.IsAlive(session.Pid, session.Id))
            {
                return tmux.TakeLaunchError(session.Id) is { } error
                    ? "The claude command cannot be started: " + error
                    : "The session ended while it started. Check on the machine that claude is installed and signed in.";
            }

            if (files.Exists(tmux.ClaudePid(session.Id)))
            {
                return null;
            }

            await Task.Delay(timings.Poll, ct).ConfigureAwait(false);
        }

        return "The session did not get past its start dialogs. Start claude in the folder once and answer them.";
    }

    private void Fail(AgentSession session, string error)
    {
        session.State = new SessionReport(SessionStatus.Failed, Error: error);
        AgentLog.SessionFailed(logger, session.Id, error);
    }
}
