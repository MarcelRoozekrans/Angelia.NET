using Angelia.NET.Persistence;

namespace Angelia.NET.Workers;

/// <summary>The gate for <c>spawn_session</c>: counting a machine's sessions and adding one is one step, so two spawns cannot both take the last place.</summary>
public sealed class SpawnGate : InsertGate;
