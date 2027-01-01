namespace Angelia.NET.Workers;

/// <summary>A check for an agent: whether a session could start in a folder and work without asking anything.</summary>
/// <param name="Id">The id to answer it with.</param>
/// <param name="Folder">The key of the folder.</param>
/// <param name="Tools">What the session needs next to Angelia: <c>github</c>, or the name of an MCP server. Text of the hub, only to compare.</param>
public sealed record CheckOrder(string Id, string Folder, IReadOnlyList<string> Tools);
