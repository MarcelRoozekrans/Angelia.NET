namespace Angelia.NET.Agent.Server;

/// <summary>The state of one session.</summary>
/// <param name="Status">One of the values in <see cref="Sessions.SessionStatus"/>.</param>
/// <param name="Link">The Remote Control link, when it is known.</param>
/// <param name="Error">Why the session failed.</param>
/// <param name="WorktreeKept">Whether the worktree of a session stayed on this machine when it ended, because something in it would be lost or because that is not certain.</param>
internal sealed record SessionReport(string Status, string? Link = null, string? Error = null, bool WorktreeKept = false);
