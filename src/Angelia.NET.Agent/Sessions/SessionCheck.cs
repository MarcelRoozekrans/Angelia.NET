using ZeroAlloc.Results;

namespace Angelia.NET.Agent.Sessions;

/// <summary>Everything that must be in order before a session that nobody watches can start, as one list. It changes nothing and starts no session.</summary>
internal sealed class SessionCheck(FolderCheck folders, ClaudeCheck claude)
{
    /// <summary>
    /// Every point for a session in the folder with the key <paramref name="key"/>, in a fixed order, and then one for each
    /// of <paramref name="tools"/>. <paramref name="found"/> is what <see cref="SessionFolder.Find"/> says for the key.
    /// </summary>
    public async Task<IReadOnlyList<CheckPoint>> RunAsync(string key, Result<string, string> found, IReadOnlyList<string> tools, CancellationToken ct)
    {
        var folder = folders.RunAsync(key, found, ct);
        var ready = claude.RunAsync(key, found.IsSuccess ? found.Value : null, tools, ct);
        await Task.WhenAll(folder, ready).ConfigureAwait(false);
        return [.. await folder.ConfigureAwait(false), .. await ready.ConfigureAwait(false)];
    }
}
