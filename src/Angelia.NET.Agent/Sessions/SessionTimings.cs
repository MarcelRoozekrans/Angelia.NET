namespace Angelia.NET.Agent.Sessions;

/// <summary>How long the agent waits. A type of its own, so a test does not have to wait as long.</summary>
/// <param name="Start">How long a session may take to get past its start dialogs.</param>
/// <param name="Poll">How often the agent looks at a session.</param>
/// <param name="Retry">How long it waits after a failed call to the server.</param>
/// <param name="Command">How long a command that checks the machine may take. The answer has to reach a hub that waits for it.</param>
/// <param name="Worktree">How long making a worktree may take, with the fetch before it, and how long removing one. A large repository needs a while. It starts once nothing else works on the worktrees of the same clone.</param>
/// <param name="Again">How often the agent says that a session is still starting. The server gives up on one after 5 minutes without a report, and a start can wait longer for its turn.</param>
/// <param name="Answer">How long a check may take with sending its answer. A hub waits half a minute for it.</param>
internal sealed record SessionTimings(TimeSpan Start, TimeSpan Poll, TimeSpan Retry, TimeSpan Command, TimeSpan Worktree, TimeSpan Again, TimeSpan Answer)
{
    public static readonly SessionTimings Default = new(TimeSpan.FromSeconds(60), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(28));
}
