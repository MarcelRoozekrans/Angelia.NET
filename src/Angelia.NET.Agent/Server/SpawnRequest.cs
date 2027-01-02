namespace Angelia.NET.Agent.Server;

/// <summary>A session to start. Exactly one of <see cref="Goal"/> and <see cref="Prompt"/> is there.</summary>
/// <param name="Id">The id of the session.</param>
/// <param name="Folder">The key of the folder.</param>
/// <param name="Name">The name of the session.</param>
/// <param name="Goal">Text of the hub: what must hold when the session is done.</param>
/// <param name="Prompt">Text of the hub: a task to do once.</param>
/// <param name="Channel">The channel the session posts on.</param>
/// <param name="Tools">What the session needs next to Angelia, by name. Names are only ever compared. An older server does not send them.</param>
internal sealed record SpawnRequest(string Id, string Folder, string Name, string? Goal, string? Prompt, string Channel, IReadOnlyList<string>? Tools = null);
