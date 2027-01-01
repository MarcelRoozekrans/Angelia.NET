using System.Globalization;
using System.Text;
using ZeroAlloc.Results;

namespace Angelia.NET.Agent.Configuration;

/// <summary>Where the agent keeps its own files and finds those of Claude Code.</summary>
/// <param name="State">The agent's own folder, for the socket of its tmux server, the files that start a session and the worktrees of the sessions.</param>
/// <param name="ClaudeFolder">Claude Code's folder, which has a file for each session that runs.</param>
/// <param name="ClaudeConfig">Claude Code's config file, which says which folders are trusted.</param>
/// <param name="Launcher">The agent's own binary, which tmux starts to become <c>claude</c>.</param>
/// <param name="ClaudeConfigDir">What a session gets as <c>CLAUDE_CONFIG_DIR</c>, or null when it gets none. Claude Code treats its default folder and that same folder in the variable differently.</param>
internal sealed record AgentPaths(string State, string ClaudeFolder, string ClaudeConfig, string Launcher, string? ClaudeConfigDir = null)
{
    public const string ClaudeConfigDirVariable = "CLAUDE_CONFIG_DIR";

    /// <summary>The longest path of a socket on Linux, without the zero that ends it.</summary>
    private const int MaxSocketPath = 107;

    /// <summary>The socket of the agent's own tmux server, apart from any tmux server of the user.</summary>
    public string TmuxSocket => Path.Combine(State, "tmux.sock");

    /// <summary>The folder with the git worktree of each session, apart from every clone.</summary>
    public string Worktrees => Path.Combine(State, "worktrees");

    /// <summary>Makes the agent's own folder, which only its user may enter.</summary>
    public void CreateState() => CreatePrivate(State);

    /// <summary>Makes the agent's own folder and the one for the worktrees in it.</summary>
    public void CreateWorktrees()
    {
        // First, because a folder that is only made on the way gets the default mode.
        CreateState();
        CreatePrivate(Worktrees);
    }

    /// <summary>The paths for this environment, or why the agent cannot work with them.</summary>
    public static Result<AgentPaths, string> FromEnvironment(Func<string, string?> environment)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
        var state = environment("XDG_STATE_HOME") is { } xdg && Path.IsPathFullyQualified(xdg) ? xdg : Path.Combine(home, ".local", "state");
        var claude = environment(ClaudeConfigDirVariable) is { Length: > 0 } configured ? Path.GetFullPath(configured) : null;
        var paths = new AgentPaths(
            Path.Combine(state, "angelia-agent"),
            claude ?? Path.Combine(home, ".claude"),
            Path.Combine(claude ?? home, ".claude.json"),
            Environment.ProcessPath!,
            claude);
        var length = Encoding.UTF8.GetByteCount(paths.TmuxSocket);
        return length <= MaxSocketPath
            ? Result<AgentPaths, string>.Success(paths)
            : Result<AgentPaths, string>.Failure(string.Create(
                CultureInfo.InvariantCulture,
                $"The path of its tmux socket, {paths.TmuxSocket}, is {length} bytes long, and a socket takes at most {MaxSocketPath}. Set XDG_STATE_HOME to a shorter folder."));
    }

    private static void CreatePrivate(string folder) =>
        Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
}
