using Angelia.NET.Agent.Configuration;
using ZeroAlloc.Results;

namespace Angelia.NET.Agent.Sessions;

/// <summary>Finds the folder that a hub names by its key.</summary>
internal static class SessionFolder
{
    /// <summary>The error for a key that is not in the config.</summary>
    public static string Unknown(string key) => $"This machine has no folder '{key}'.";

    /// <summary>
    /// The path of the folder, without symbolic links, because Claude Code sees it that way and trust counts for that
    /// path. Or why there is none, in words that do not name the path.
    /// </summary>
    public static Result<string, string> Find(AgentSettings settings, string key)
    {
        if (!settings.Folders.TryGetValue(key, out var configured))
        {
            return Result<string, string>.Failure(Unknown(key));
        }

        return Native.RealPath(configured) is { } folder && Directory.Exists(folder)
            ? Result<string, string>.Success(folder)
            : Result<string, string>.Failure($"The folder '{key}' does not exist any more.");
    }
}
