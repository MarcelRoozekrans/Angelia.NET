using Angelia.NET.Common;

namespace Angelia.NET.Workers;

/// <summary>Wake-ups per session id: a report of the agent notifies, <c>spawn_session</c> and <c>stop_session</c> sleep.</summary>
public sealed class SessionSignals() : WakeSignals<string>(StringComparer.Ordinal);
