using Angelia.NET.Agent.Configuration;

namespace Angelia.NET.Agent.Sessions;

/// <summary>Everything that must be in order before a session that nobody watches can start, as one list. It changes nothing and starts no session.</summary>
internal sealed class SessionCheck(AgentSettings settings, FolderCheck folders, ClaudeCheck claude)
{
    /// <summary>Every point for a session in the folder with the key <paramref name="key"/>, in a fixed order, and then one for each of <paramref name="tools"/>.</summary>
    public async Task<IReadOnlyList<CheckPoint>> RunAsync(string key, IReadOnlyList<string> tools, CancellationToken ct)
    {
        var found = SessionFolder.Find(settings, key);
        var folder = folders.RunAsync(key, ct);
        var ready = claude.RunAsync(key, found.IsSuccess ? found.Value : null, tools, ct);
        await Task.WhenAll(folder, ready).ConfigureAwait(false);
        return [.. await folder.ConfigureAwait(false), .. await ready.ConfigureAwait(false)];
    }
}
