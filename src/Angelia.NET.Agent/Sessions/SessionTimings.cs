namespace Angelia.NET.Agent.Sessions;

/// <summary>How long the agent waits. A type of its own, so a test does not have to wait as long.</summary>
/// <param name="Start">How long a session may take to get past its start dialogs.</param>
/// <param name="Poll">How often the agent looks at a session.</param>
/// <param name="Retry">How long it waits after a failed call to the server.</param>
internal sealed record SessionTimings(TimeSpan Start, TimeSpan Poll, TimeSpan Retry)
{
    public static readonly SessionTimings Default = new(TimeSpan.FromSeconds(60), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(5));
}
