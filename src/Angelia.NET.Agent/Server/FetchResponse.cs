namespace Angelia.NET.Agent.Server;

/// <summary>What a hub asked of this machine. Every request to start a session is handed out once.</summary>
/// <param name="Spawn">The sessions to start.</param>
/// <param name="Stop">The ids of the sessions to stop.</param>
/// <param name="Check">The checks to do. An older server does not send them.</param>
internal sealed record FetchResponse(IReadOnlyList<SpawnRequest> Spawn, IReadOnlyList<string> Stop, IReadOnlyList<CheckRequest>? Check = null);
