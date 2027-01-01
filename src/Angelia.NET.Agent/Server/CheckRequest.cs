namespace Angelia.NET.Agent.Server;

/// <summary>A check whether a session could start in a folder.</summary>
/// <param name="Id">The id to answer it with.</param>
/// <param name="Folder">The key of the folder.</param>
/// <param name="Tools">What the session needs next to Angelia. Text of the hub, which is only ever compared.</param>
internal sealed record CheckRequest(string Id, string Folder, IReadOnlyList<string> Tools);
