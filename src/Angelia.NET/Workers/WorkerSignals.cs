using Angelia.NET.Common;

namespace Angelia.NET.Workers;

/// <summary>Wake-ups per machine: <c>spawn_session</c>, <c>stop_session</c> and <c>check_session</c> notify, the agent's fetch of its requests sleeps.</summary>
public sealed class WorkerSignals() : WakeSignals<string>(StringComparer.Ordinal);
