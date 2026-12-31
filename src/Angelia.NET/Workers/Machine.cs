using System.Text.Json.Serialization;

namespace Angelia.NET.Workers;

/// <param name="Name">The machine's name in <c>Angelia:Workers</c>.</param>
/// <param name="Online">Whether its agent reported within the last three heartbeat intervals.</param>
/// <param name="Folders">The keys of the folders its agent last reported; empty when it has not reported since the server started.</param>
/// <param name="MaxSessions">How many sessions may be active on it. Not part of what a hub sees: a spawn that is one too many says so.</param>
public sealed record Machine(string Name, bool Online, IReadOnlyList<string> Folders, [property: JsonIgnore] int MaxSessions);
