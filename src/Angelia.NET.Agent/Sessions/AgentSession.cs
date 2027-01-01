using Angelia.NET.Agent.Server;

namespace Angelia.NET.Agent.Sessions;

/// <summary>One session on this machine, and what the server was told about it.</summary>
internal sealed class AgentSession(string id)
{
    public string Id => id;

    /// <summary>
    /// Held while the window is made and while the end of a start or a stop is written, so a stop comes before each or
    /// after it, never halfway. It is not disposed, because something can still hold it when the session is forgotten; a
    /// semaphore whose wait handle was never asked for has nothing to free.
    /// </summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);

    /// <summary>The process of the <see cref="Launcher"/>, which is there as long as the session is, or 0 before there is one.</summary>
    public int Pid { get; set; }

    /// <summary>Set when the session is being ended, so that its end is not taken for a failure.</summary>
    public bool Stopping { get; set; }

    /// <summary>
    /// Cancelled by a stop that comes before there is a process. Making a worktree holds the <see cref="Gate"/>, and can
    /// take long, so the stop ends that first. Like the gate it is never disposed; without a timer it has nothing to free.
    /// </summary>
    public CancellationTokenSource StartGivenUp { get; } = new();

    /// <summary>The state as it is now.</summary>
    public SessionReport State { get; set; } = new(SessionStatus.Starting);

    /// <summary>
    /// Whether the agent knows only that it must be stopped, and not that it was starting here. What its state says until
    /// then is no news for the server.
    /// </summary>
    public bool OnlyToStop { get; init; }

    /// <summary>The last state that the server took. It knows a new session as starting.</summary>
    public SessionReport Reported { get; set; } = new(SessionStatus.Starting);

    public bool HasEnded => State.Status is SessionStatus.Failed or SessionStatus.Stopped;
}
