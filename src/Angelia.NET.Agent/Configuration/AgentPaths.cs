namespace Angelia.NET.Agent.Configuration;

/// <summary>Where the agent keeps its own files and finds those of Claude Code.</summary>
/// <param name="State">The agent's own folder, for the socket of its tmux server and the files that start a session.</param>
/// <param name="ClaudeFolder">Claude Code's folder, which has a file for each session that runs.</param>
/// <param name="ClaudeConfig">Claude Code's config file, which says which folders are trusted.</param>
/// <param name="Launcher">The agent's own binary, which tmux starts to become <c>claude</c>.</param>
internal sealed record AgentPaths(string State, string ClaudeFolder, string ClaudeConfig, string Launcher)
{
    /// <summary>The socket of the agent's own tmux server, apart from any tmux server of the user.</summary>
    public string TmuxSocket => Path.Combine(State, "tmux.sock");

    public static AgentPaths FromEnvironment(Func<string, string?> environment)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
        var state = environment("XDG_STATE_HOME") is { } xdg && Path.IsPathFullyQualified(xdg) ? xdg : Path.Combine(home, ".local", "state");
        var claude = environment("CLAUDE_CONFIG_DIR") is { Length: > 0 } configured ? Path.GetFullPath(configured) : null;
        return new AgentPaths(
            Path.Combine(state, "angelia-agent"),
            claude ?? Path.Combine(home, ".claude"),
            Path.Combine(claude ?? home, ".claude.json"),
            Environment.ProcessPath!);
    }
}
