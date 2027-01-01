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
    AgentSettings settings, AgentPaths paths, SessionTimings timings, Tmux tmux, FolderTrust trust, Worktrees worktrees, ILogger<SessionManager> logger)
{
    private const int MaxIdLength = 64;

    /// <summary>What the server takes.</summary>
    private const int MaxErrorLength = 1000;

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

        var error = await LaunchAsync(session, request, ct).ConfigureAwait(false);
        await FinishStartAsync(session, error, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Waits until a session whose process is there is ready, and ends it when it does not get that far. The end of a
    /// start is written under the gate, as a stop is, so a session that was stopped is never said to run.
    /// </summary>
    public async Task FinishStartAsync(AgentSession session, string? error, CancellationToken ct)
    {
        // A session without a process failed or was stopped before it had one.
        if (error is null && session.Pid != 0)
        {
            error = await WaitUntilReadyAsync(session, ct).ConfigureAwait(false);
        }

        await session.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (session.Stopping || (session.Pid == 0 && session.StartGivenUp.IsCancellationRequested))
            {
                // The stop says how it ended.
                return;
            }

            if (error is null)
            {
                session.State = new SessionReport(SessionStatus.Running, ClaudeSessionFile.Link(tmux.Claude(session.Id)));
                AgentLog.SessionStarted(logger, session.Id);
                return;
            }

            // What did start must not stay behind.
            var ended = true;
            if (session.Pid != 0)
            {
                ended = await SessionProcesses.EndAsync(session.Id, session.Pid, ct).ConfigureAwait(false);
                await tmux.CloseAsync(session.Id, ct).ConfigureAwait(false);
            }

            Fail(session, error, ended ? await SettleAsync(session.Id, ct).ConfigureAwait(false) : worktrees.Keep(session.Id));
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <summary>
    /// Finds the sessions that an earlier run of the agent left in tmux. Returns those that were still starting, for
    /// <see cref="FinishStartAsync"/>.
    /// </summary>
    public async Task<IReadOnlyList<AgentSession>> TakeOverAsync(CancellationToken ct)
    {
        var starting = new List<AgentSession>();
        foreach (var (id, pid) in await tmux.ListAsync(ct).ConfigureAwait(false))
        {
            if (!IsId(id) || !SessionProcesses.IsAlive(pid, id))
            {
                continue;
            }

            var session = new AgentSession(id) { Pid = pid };
            if (!_sessions.TryAdd(id, session))
            {
                continue;
            }

            if (ClaudeSessionFile.Exists(tmux.Claude(id)))
            {
                session.State = new SessionReport(SessionStatus.Running, ClaudeSessionFile.Link(tmux.Claude(id)));
            }
            else
            {
                starting.Add(session);
            }

            AgentLog.SessionTakenOver(logger, id);
        }

        return starting;
    }

    /// <summary>
    /// Brings the state of a running session up to date. True when its process has ended, so that a stop can clean up
    /// what it left behind.
    /// </summary>
    public bool Refresh(AgentSession session)
    {
        if (!session.Gate.Wait(0, CancellationToken.None))
        {
            return false;
        }

        try
        {
            if (session.Stopping || !string.Equals(session.State.Status, SessionStatus.Running, StringComparison.Ordinal))
            {
                return false;
            }

            if (!SessionProcesses.IsAlive(session.Pid, session.Id))
            {
                return true;
            }

            // The link comes a little after the start, and a file that cannot be read for once does not take it away.
            if (ClaudeSessionFile.Link(tmux.Claude(session.Id)) is { } link)
            {
                session.State = session.State with { Link = link };
            }

            return false;
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <summary>
    /// Which of the sessions that the server takes for running must be stopped: the ones that are gone from this machine,
    /// for example after a reboot, and the ones whose result was posted longer ago than the time-out.
    /// One that is being stopped is left to that, because a stop can take longer than the time between two heartbeats.
    /// </summary>
    public IEnumerable<string> ToStop(IReadOnlyList<RunningSession> running)
    {
        foreach (var session in running)
        {
            if (!_sessions.TryGetValue(session.Id, out var known))
            {
                AgentLog.SessionGone(logger, session.Id);
                yield return session.Id;
            }
            else if (!known.Stopping && session.ResultAgeSeconds is { } age && age >= settings.ResultTimeout.TotalSeconds)
            {
                AgentLog.SessionTimedOut(logger, session.Id);
                yield return session.Id;
            }
        }
    }

    /// <summary>
    /// Stops a session: ends every process of it, closes its window and removes its worktree when nothing in it would be
    /// lost. An id that this machine has no process for is simply gone, so it is reported as stopped.
    /// </summary>
    public async Task StopAsync(string id, CancellationToken ct)
    {
        if (!IsId(id))
        {
            AgentLog.InvalidId(logger);
            return;
        }

        var session = _sessions.GetOrAdd(id, static i => new AgentSession(i) { OnlyToStop = true });
        await session.StartGivenUp.CancelAsync().ConfigureAwait(false);
        await session.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (session.HasEnded)
            {
                return;
            }

            session.Stopping = true;
            if (session.Pid == 0)
            {
                // An earlier run of the agent can have started it. Its launcher must not be ended before its work is done.
                session.Pid = (await tmux.ListAsync(ct).ConfigureAwait(false))
                    .FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.Ordinal) && SessionProcesses.IsAlive(s.Pid, id)).Pid;
            }

            if (await SessionProcesses.EndAsync(id, session.Pid, ct).ConfigureAwait(false))
            {
                await tmux.CloseAsync(id, ct).ConfigureAwait(false);
                session.State = session.State with
                {
                    Status = SessionStatus.Stopped,
                    WorktreeKept = await SettleAsync(id, ct).ConfigureAwait(false),
                };
                AgentLog.SessionStopped(logger, id);
            }
            else
            {
                AgentLog.SessionNotStopped(logger, id);
            }
        }
        finally
        {
            // One that could not be ended still runs, so it is not reported as stopped. The next request tries again.
            session.Stopping = session.HasEnded;
            session.Gate.Release();
        }
    }

    /// <summary>Marks a session that was still starting as failed, after an error that the agent did not expect.</summary>
    public async Task FailUnexpectedlyAsync(string id)
    {
        if (!_sessions.TryGetValue(id, out var session))
        {
            return;
        }

        await session.Gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (string.Equals(session.State.Status, SessionStatus.Starting, StringComparison.Ordinal))
            {
                // With a process, something can still be working in the worktree.
                Fail(
                    session,
                    "The agent could not start the session. Its log on the machine says why.",
                    session.Pid == 0 ? await worktrees.SettleAsync(id, CancellationToken.None).ConfigureAwait(false) : worktrees.Keep(id));
            }
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <summary>
    /// The sessions that an earlier run of the agent did not finish with: they are gone, for example after a reboot, and
    /// their worktree is still there. A stop settles that. Called after <see cref="TakeOverAsync"/>, which knows the ones
    /// that still run.
    /// </summary>
    public IReadOnlyList<string> LeftBehind() => [.. worktrees.Unsettled().Where(id => IsId(id) && !_sessions.ContainsKey(id))];

    /// <summary>Forgets a session that ended and whose end the server knows.</summary>
    public void Forget(AgentSession session)
    {
        // Without the mark the next run looks at the worktree again, and then it still has to know this.
        if (!session.State.WorktreeKept || worktrees.MarkKept(session.Id))
        {
            tmux.ForgetLeftProcess(session.Id);
        }

        _sessions.TryRemove(session.Id, out _);
    }

    /// <summary>Removes the worktree of a session that has ended, unless something would be lost or may still use it. True when it stays.</summary>
    private async Task<bool> SettleAsync(string id, CancellationToken ct) =>
        tmux.HasLeftProcess(id) ? worktrees.Keep(id) : await worktrees.SettleAsync(id, ct).ConfigureAwait(false);

    /// <summary>The ids of the server are letters and digits. The id becomes a name in tmux and a file name.</summary>
    private static bool IsId(string id) => id.Length is > 0 and <= MaxIdLength && id.All(char.IsAsciiLetterOrDigit);

    private AgentSession? Add(string id)
    {
        var session = new AgentSession(id);
        lock (_adding)
        {
            if (_sessions.ContainsKey(id))
            {
                return null;
            }

            // Before anyone else can see the session, so this needs no gate.
            if (_sessions.Values.Count(static s => !s.HasEnded) >= settings.MaxSessions)
            {
                Fail(session, $"This machine is at its maximum of {settings.MaxSessions} sessions.");
            }

            // A stop can have added it in the meantime.
            return _sessions.TryAdd(id, session) && !session.HasEnded ? session : null;
        }
    }

    /// <summary>Makes the worktree and the window of the session. Returns what went wrong, or null.</summary>
    private async Task<string?> LaunchAsync(AgentSession session, SpawnRequest request, CancellationToken ct)
    {
        var prepared = Prepare(request);
        if (!prepared.IsSuccess)
        {
            return prepared.Error;
        }

        await session.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var start = CancellationTokenSource.CreateLinkedTokenSource(ct, session.StartGivenUp.Token);
            Result<string, string> folder;
            try
            {
                start.Token.ThrowIfCancellationRequested();
                folder = await worktrees.CreateAsync(session.Id, request.Folder, prepared.Value.Folder, start.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // A stop came first, and says how it ended.
                return null;
            }

            if (!folder.IsSuccess)
            {
                return folder.Error;
            }

            var launch = new LaunchFile(settings.Claude, folder.Value, prepared.Value.Arguments, paths.ClaudeConfigDir, paths.ClaudeFolder);
            var pid = await tmux.StartAsync(session.Id, launch, ct).ConfigureAwait(false);
            if (!pid.IsSuccess)
            {
                return "The session could not be started in tmux: " + pid.Error;
            }

            session.Pid = pid.Value;
            await SessionProcesses.WaitUntilMarkedAsync(session.Pid, session.Id, ct).ConfigureAwait(false);
            return null;
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <summary>The folder in the clone and the arguments of <c>claude</c>, or why the request is refused. It changes nothing yet.</summary>
    private Result<(string Folder, IReadOnlyList<string> Arguments), string> Prepare(SpawnRequest request)
    {
        if (!settings.Folders.TryGetValue(request.Folder, out var configured))
        {
            return Result<(string Folder, IReadOnlyList<string> Arguments), string>.Failure($"This machine has no folder '{request.Folder}'.");
        }

        // Claude Code sees the folder without symbolic links, so that is the one that must be trusted.
        if (Native.RealPath(configured) is not { } folder || !Directory.Exists(folder))
        {
            return Result<(string Folder, IReadOnlyList<string> Arguments), string>.Failure($"The folder '{request.Folder}' does not exist any more.");
        }

        if (!trust.IsAccepted(folder))
        {
            return Result<(string Folder, IReadOnlyList<string> Arguments), string>.Failure(
                $"The trust of the folder '{request.Folder}' is not accepted on this machine. Start claude in it once and accept the trust dialog.");
        }

        var arguments = ClaudeCommand.Arguments(request, settings.PermissionMode);
        return arguments.IsSuccess
            ? Result<(string Folder, IReadOnlyList<string> Arguments), string>.Success((folder, arguments.Value))
            : Result<(string Folder, IReadOnlyList<string> Arguments), string>.Failure(arguments.Error);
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

            if (ClaudeSessionFile.Exists(tmux.Claude(session.Id)))
            {
                return null;
            }

            await Task.Delay(timings.Poll, ct).ConfigureAwait(false);
        }

        return "The session did not get past its start dialogs. Start claude in the folder once and answer them.";
    }

    private void Fail(AgentSession session, string error, bool worktreeKept = false)
    {
        session.State = new SessionReport(
            SessionStatus.Failed, Error: error.Length > MaxErrorLength ? error[..MaxErrorLength] : error, WorktreeKept: worktreeKept);
        AgentLog.SessionFailed(logger, session.Id, error);
    }
}
