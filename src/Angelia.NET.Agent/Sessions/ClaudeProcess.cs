namespace Angelia.NET.Agent.Sessions;

/// <summary>The <c>claude</c> of a session, as its launcher wrote it down.</summary>
/// <param name="Pid">The process id.</param>
/// <param name="Folder">Claude Code's folder for that process. A later run of the agent can have another one.</param>
internal sealed record ClaudeProcess(int Pid, string Folder);
