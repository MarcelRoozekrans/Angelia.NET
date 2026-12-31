using Angelia.NET.Agent.Server;

namespace Angelia.NET.Agent.Sessions;

/// <summary>One session on this machine, and what the server was told about it.</summary>
internal sealed class AgentSession(string id) : IDisposable
{
    public string Id => id;

    /// <summary>Held while the window is made, so a stop comes before it or after it, never halfway.</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);

    /// <summary>The process of the <see cref="Launcher"/>, which is there as long as the session is, or 0 before there is one.</summary>
    public int Pid { get; set; }

    /// <summary>Set when the session is being ended, so that its end is not taken for a failure.</summary>
    public bool Stopping { get; set; }

    /// <summary>The state as it is now.</summary>
    public SessionReport State { get; set; } = new(SessionStatus.Starting);

    /// <summary>The last state that the server took. It knows a new session as starting.</summary>
    public SessionReport Reported { get; set; } = new(SessionStatus.Starting);

    public bool HasEnded => State.Status is SessionStatus.Failed or SessionStatus.Stopped;

    public void Dispose() => Gate.Dispose();
}
