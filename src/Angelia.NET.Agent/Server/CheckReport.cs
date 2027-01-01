using Angelia.NET.Agent.Sessions;

namespace Angelia.NET.Agent.Server;

/// <summary>The answer to a <see cref="CheckRequest"/>.</summary>
/// <param name="Points">Everything that the agent looked at.</param>
internal sealed record CheckReport(IReadOnlyList<CheckPoint> Points);
