namespace Angelia.NET.Agent.Server;

/// <summary>Says that the agent is there, and what a hub can ask of it.</summary>
/// <param name="Folders">The keys of the folders, never their paths.</param>
/// <param name="MaxSessions">How many sessions may run at the same time.</param>
/// <param name="IntervalSeconds">How often this is sent.</param>
internal sealed record HeartbeatRequest(IReadOnlyList<string> Folders, int MaxSessions, int IntervalSeconds);
