namespace Angelia.NET.Agent.Server;

/// <summary>What the server knows about this machine.</summary>
/// <param name="Sessions">The sessions that the agent last reported as running.</param>
internal sealed record HeartbeatResponse(IReadOnlyList<RunningSession> Sessions);
