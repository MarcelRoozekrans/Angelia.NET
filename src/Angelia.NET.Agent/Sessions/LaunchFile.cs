namespace Angelia.NET.Agent.Sessions;

/// <summary>What the launcher starts. It goes through a file, so that text of a hub is never an argument of tmux.</summary>
/// <param name="Command">The full path of the <c>claude</c> command.</param>
/// <param name="Folder">The folder to start in.</param>
/// <param name="Arguments">The arguments, one by one.</param>
internal sealed record LaunchFile(string Command, string Folder, IReadOnlyList<string> Arguments);
