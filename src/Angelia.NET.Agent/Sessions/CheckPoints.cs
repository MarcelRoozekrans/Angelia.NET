namespace Angelia.NET.Agent.Sessions;

/// <summary>The fixed names of the points that the agent checks.</summary>
internal static class CheckPoints
{
    /// <summary>The folder is in the config and exists.</summary>
    public const string Folder = "folder";

    /// <summary>The user accepted the trust of the folder.</summary>
    public const string FolderTrust = "folder_trust";

    /// <summary>The folder is in a git clone with a remote <c>origin</c>.</summary>
    public const string GitClone = "git_clone";

    /// <summary><c>origin</c> can be reached and has a default branch.</summary>
    public const string GitRemote = "git_remote";

    /// <summary>Claude Code is signed in to claude.ai.</summary>
    public const string ClaudeSignIn = "claude_sign_in";

    /// <summary>The permission mode in the config never waits for an answer.</summary>
    public const string PermissionMode = "permission_mode";

    /// <summary>No MCP server in the folder waits for approval.</summary>
    public const string McpServers = "mcp_servers";

    /// <summary>Claude Code is connected to the server of this agent.</summary>
    public const string Angelia = "angelia";

    /// <summary>The plugins that a session needs are installed and enabled.</summary>
    public const string Plugins = "plugins";

    /// <summary>Comes before the name of a tool that the hub asked for, so that it cannot be taken for one of the others.</summary>
    public const string ToolPrefix = "tool:";
}
