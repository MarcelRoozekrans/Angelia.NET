namespace Angelia.NET.Agent.Sessions;

/// <summary>What the launcher starts. It goes through a file, so that text of a hub is never an argument of tmux.</summary>
/// <param name="Command">The full path of the <c>claude</c> command.</param>
/// <param name="Folder">The folder to start in.</param>
/// <param name="Arguments">The arguments, one by one.</param>
/// <param name="ClaudeConfigDir">What <c>CLAUDE_CONFIG_DIR</c> is set to, or null to leave it out. The tmux server outlives the agent, so the environment it hands on can be an old one.</param>
/// <param name="ClaudeFolder">Claude Code's folder that goes with it, for <see cref="ClaudeProcess"/>.</param>
internal sealed record LaunchFile(string Command, string Folder, IReadOnlyList<string> Arguments, string? ClaudeConfigDir, string ClaudeFolder);
