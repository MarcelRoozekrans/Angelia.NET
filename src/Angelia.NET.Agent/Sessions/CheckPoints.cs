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
}
