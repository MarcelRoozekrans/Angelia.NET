namespace Angelia.NET.Agent.Configuration;

/// <summary>The checked settings of the agent.</summary>
/// <param name="Server">The server's address, https or on this machine.</param>
/// <param name="Machine">This machine's name.</param>
/// <param name="WorkerKey">The credential for the server.</param>
/// <param name="Claude">The full path of the <c>claude</c> command.</param>
/// <param name="PermissionMode">The permission mode of every session.</param>
/// <param name="MaxSessions">How many sessions may run at the same time.</param>
/// <param name="Folders">The full path of each allowed folder, by its key.</param>
/// <param name="ResultTimeout">How long a session that posted its result stays open.</param>
/// <param name="Heartbeat">How often the agent reports that it is there.</param>
internal sealed record AgentSettings(
    Uri Server,
    string Machine,
    WorkerKey WorkerKey,
    string Claude,
    string PermissionMode,
    int MaxSessions,
    IReadOnlyDictionary<string, string> Folders,
    TimeSpan ResultTimeout,
    TimeSpan Heartbeat);
