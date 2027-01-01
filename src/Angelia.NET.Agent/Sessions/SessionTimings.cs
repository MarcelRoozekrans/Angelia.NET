namespace Angelia.NET.Agent.Sessions;

/// <summary>How long the agent waits. A type of its own, so a test does not have to wait as long.</summary>
/// <param name="Start">How long a session may take to get past its start dialogs.</param>
/// <param name="Poll">How often the agent looks at a session.</param>
/// <param name="Retry">How long it waits after a failed call to the server.</param>
/// <param name="Command">How long a command that checks the machine may take. The answer has to reach a hub that waits for it.</param>
/// <param name="Answer">How long a check may take with sending its answer. A hub waits half a minute for it.</param>
internal sealed record SessionTimings(TimeSpan Start, TimeSpan Poll, TimeSpan Retry, TimeSpan Command, TimeSpan Answer)
{
    public static readonly SessionTimings Default = new(TimeSpan.FromSeconds(60), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(28));
}
