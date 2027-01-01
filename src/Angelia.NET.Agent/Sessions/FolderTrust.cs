using System.Text.Json;
using Angelia.NET.Agent.Configuration;

namespace Angelia.NET.Agent.Sessions;

/// <summary>
/// Whether Claude Code starts in a folder without asking to trust it. It only reads the answer that the user gave; the
/// agent never gives one. See docs/agent-notes.md for the rules.
/// </summary>
internal sealed class FolderTrust(AgentPaths paths)
{
    /// <summary>Whether the trust of <paramref name="folder"/>, a path without symbolic links, is accepted. When in doubt it is not.</summary>
    public bool IsAccepted(string folder)
    {
        try
        {
            using var config = JsonDocument.Parse(File.ReadAllBytes(paths.ClaudeConfig));
            if (config.RootElement.ValueKind != JsonValueKind.Object
                || !config.RootElement.TryGetProperty("projects", out var projects)
                || projects.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            // In a git repository only the root counts. Outside of one, a folder above it counts as well.
            return RepositoryRoot(folder) is { } root
                ? HasEntry(projects, root)
                : Upwards(folder).Any(f => HasEntry(projects, f));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return false;
        }
    }

    private static bool HasEntry(JsonElement projects, string folder) =>
        projects.TryGetProperty(folder, out var project)
        && project.ValueKind == JsonValueKind.Object
        && project.TryGetProperty("hasTrustDialogAccepted", out var accepted)
        && accepted.ValueKind == JsonValueKind.True;

    private static string? RepositoryRoot(string folder)
    {
        foreach (var candidate in Upwards(folder))
        {
            var git = Path.Combine(candidate, ".git");
            if (Directory.Exists(git))
            {
                return candidate;
            }

            if (File.Exists(git))
            {
                return MainCheckout(candidate, File.ReadAllText(git)) ?? candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// For the <c>.git</c> file of a worktree, <c>gitdir: &lt;root&gt;/.git/worktrees/&lt;name&gt;</c>, the root of the main
    /// checkout. The path in it can be relative to <paramref name="worktree"/>.
    /// </summary>
    private static string? MainCheckout(string worktree, string pointer)
    {
        const string prefix = "gitdir:";
        if (!pointer.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var worktrees = Path.GetDirectoryName(Path.GetFullPath(pointer[prefix.Length..].Trim(), worktree));
        var git = Path.GetDirectoryName(worktrees);
        return string.Equals(Path.GetFileName(worktrees), "worktrees", StringComparison.Ordinal)
            && string.Equals(Path.GetFileName(git), ".git", StringComparison.Ordinal)
                ? Path.GetDirectoryName(git)
                : null;
    }

    private static IEnumerable<string> Upwards(string folder)
    {
        for (var current = folder; current is not null; current = Path.GetDirectoryName(current))
        {
            yield return current;
        }
    }
}
