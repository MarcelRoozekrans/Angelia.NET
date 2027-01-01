using System.Collections.Concurrent;
using Angelia.NET.Agent.Configuration;
using Microsoft.Extensions.Logging;
using ZeroAlloc.Results;

namespace Angelia.NET.Agent.Sessions;

/// <summary>
/// The git worktree of each session, in a folder of the agent with the id of the session as its name. Sessions do not
/// touch the clone, so they cannot get in each other's way or in that of the user. A worktree is removed after its
/// session when nothing in it would be lost, and stays otherwise. Only what is in the folder of the agent is ever removed.
/// </summary>
internal sealed class Worktrees(AgentPaths paths, SessionTimings timings, ILogger<Worktrees> logger)
{
    /// <summary>
    /// The commit that a worktree started at. git keeps a ref below <c>refs/worktree</c> with the worktree itself, so it
    /// survives the agent and goes with the worktree.
    /// </summary>
    private const string StartRef = "refs/worktree/angelia-start";

    /// <summary>What comes behind the name of a worktree for the file that says that the server knows that it stays.</summary>
    private const string KeptSuffix = ".kept";

    private const int MaxLoggedError = 1000;

    /// <summary>One start at a time per clone: two fetches next to each other can want the same lock of git.</summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _clones = new(StringComparer.Ordinal);

    /// <summary>The sessions whose worktree is there and that the server was not told about yet.</summary>
    public IReadOnlyList<string> Unsettled =>
        Directory.Exists(paths.Worktrees)
            ? [.. Directory.EnumerateDirectories(paths.Worktrees).Select(static d => Path.GetFileName(d)).Where(id => !File.Exists(PathOf(id) + KeptSuffix))]
            : [];

    /// <summary>
    /// Makes the worktree of a session at the latest commit of the default branch of <c>origin</c>. Returns the folder in
    /// it that is <paramref name="folder"/> in the clone, or why there is none, in words without a path. The branch, the
    /// index, the files and the refs of the clone stay as they are. This runs the hooks of the clone, so the trust of the
    /// folder must be accepted.
    /// </summary>
    public async Task<Result<string, string>> CreateAsync(string id, string key, string folder, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timings.Worktree);
        var token = deadline.Token;
        try
        {
            if (await CommonFolderAsync(id, folder, token).ConfigureAwait(false) is not { } common
                || await RunAsync(id, folder, ["rev-parse", "--show-prefix"], token).ConfigureAwait(false) is not { } prefix)
            {
                return Result<string, string>.Failure($"The folder '{key}' is not in a git clone, so the session cannot get a worktree of its own.");
            }

            var gate = _clones.GetOrAdd(common, static _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (await FetchAsync(id, folder, token).ConfigureAwait(false) is not { } commit)
                {
                    return Result<string, string>.Failure(
                        $"The default branch of the remote 'origin' of the folder '{key}' could not be fetched. The log of the agent on the machine has what git said.");
                }

                return await AddAsync(id, key, folder, common, commit, prefix, token).ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Result<string, string>.Failure($"Making a worktree of the folder '{key}' took too long.");
        }
    }

    /// <summary>
    /// Removes the worktree of a session that has ended, unless something would be lost: a changed or an untracked file,
    /// or a last commit that is not on a branch. True when it stays, also when git cannot tell.
    /// </summary>
    public async Task<bool> SettleAsync(string id, CancellationToken ct)
    {
        var path = PathOf(id);
        if (!Directory.Exists(path))
        {
            ForgetKept(id);
            return false;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timings.Worktree);
        try
        {
            // Not forced, so git looks once more and refuses what would lose something.
            if (await HoldsNothingAsync(id, path, deadline.Token).ConfigureAwait(false)
                && await CommonFolderAsync(id, path, deadline.Token).ConfigureAwait(false) is { } common
                && await RunAsync(id, paths.Worktrees, ["--git-dir=" + common, "worktree", "remove", path], deadline.Token).ConfigureAwait(false) is not null)
            {
                ForgetKept(id);
                return false;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // It took too long, so what is left stays.
        }

        return Keep(id);
    }

    /// <summary>Leaves the worktree of a session as it is, and says in the log where it is. False when there is none.</summary>
    public bool Keep(string id)
    {
        var path = PathOf(id);
        if (!Directory.Exists(path))
        {
            return false;
        }

        AgentLog.WorktreeKept(logger, id, path);
        return true;
    }

    /// <summary>Remembers that the server knows that this worktree stays, so that a next run of the agent leaves it alone.</summary>
    public void MarkKept(string id)
    {
        if (Directory.Exists(PathOf(id)))
        {
            File.WriteAllText(PathOf(id) + KeptSuffix, "");
        }
    }

    private void ForgetKept(string id)
    {
        // Deleting a file that is not there is fine, but not in a folder that is not there.
        if (Directory.Exists(paths.Worktrees))
        {
            File.Delete(PathOf(id) + KeptSuffix);
        }
    }

    private string PathOf(string id) => Path.Combine(paths.Worktrees, id);

    /// <summary>
    /// Gets the latest commit of the default branch into the clone, without a ref for it: two fetches next to each other,
    /// also one of the user, would want to write the same one. Returns the commit.
    /// </summary>
    private async Task<string?> FetchAsync(string id, string folder, CancellationToken ct)
    {
        // The branch can be replaced between the question and the fetch, and then the commit did not come along.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (await RunAsync(id, folder, DefaultBranch.Question, ct).ConfigureAwait(false) is not { } answer || DefaultBranch.Parse(answer) is not { } branch)
            {
                return null;
            }

            if (await RunAsync(
                    id,
                    folder,
                    ["fetch", "--quiet", "--no-tags", "--no-write-fetch-head", "--no-auto-maintenance", "--no-recurse-submodules", "--refmap=", "origin", branch.Ref],
                    ct).ConfigureAwait(false) is null)
            {
                return null;
            }

            if (await RunAsync(id, folder, ["cat-file", "-e", branch.Commit + "^{commit}"], ct).ConfigureAwait(false) is not null)
            {
                return branch.Commit;
            }
        }

        return null;
    }

    private async Task<Result<string, string>> AddAsync(
        string id, string key, string folder, string common, string commit, string prefix, CancellationToken ct)
    {
        var path = PathOf(id);
        if (Path.Exists(path))
        {
            // Whatever it is, it is not of this session, so it is not taken away either.
            return Result<string, string>.Failure("There is already a worktree for a session with this id.");
        }

        Directory.CreateDirectory(paths.Worktrees, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        string? error = "git could not make a worktree of the folder '" + key + "'. The log of the agent on the machine has what it said.";
        try
        {
            if (await RunAsync(id, folder, ["worktree", "add", "--quiet", "--detach", path, commit], ct).ConfigureAwait(false) is null
                || await RunAsync(id, path, ["update-ref", StartRef, commit], ct).ConfigureAwait(false) is null)
            {
                return Result<string, string>.Failure(error);
            }

            var start = Path.TrimEndingDirectorySeparator(Path.Combine(path, prefix));
            if (!Directory.Exists(start))
            {
                error = $"The folder '{key}' is not on the default branch of its remote 'origin'.";
                return Result<string, string>.Failure(error);
            }

            error = null;
            return Result<string, string>.Success(start);
        }
        finally
        {
            if (error is not null)
            {
                await DiscardAsync(id, common, path).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Takes away what there is of a worktree that could not be made. No session was ever in it, so there is no work to
    /// lose, and this is the only place that forces a removal. It also runs when the start was cancelled.
    /// </summary>
    private async Task DiscardAsync(string id, string common, string path)
    {
        using var deadline = new CancellationTokenSource(timings.Command);
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }

            // Twice, because git locks a worktree while it makes it. The files may be gone already.
            await RunAsync(id, paths.Worktrees, ["--git-dir=" + common, "worktree", "remove", "--force", "--force", path], deadline.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            AgentLog.GitFailed(logger, id, "worktree remove", e.Message);
        }
    }

    /// <summary>Whether everything in the worktree is committed, and its last commit is on a branch or is the one it started at.</summary>
    private async Task<bool> HoldsNothingAsync(string id, string path, CancellationToken ct) =>
        await RunAsync(id, path, ["rev-parse", "--show-toplevel"], ct).ConfigureAwait(false) is { } top
        && string.Equals(top, Native.RealPath(path), StringComparison.Ordinal)
        && await RunAsync(id, path, ["status", "--porcelain", "--untracked-files=normal", "--ignore-submodules=none"], ct).ConfigureAwait(false) is ""
        && await RunAsync(id, path, ["for-each-ref", "--count=1", "--contains=HEAD", "--format=%(refname)", "refs/heads", "refs/remotes", StartRef], ct)
            .ConfigureAwait(false) is { Length: > 0 };

    private Task<string?> CommonFolderAsync(string id, string folder, CancellationToken ct) =>
        RunAsync(id, folder, ["rev-parse", "--path-format=absolute", "--git-common-dir"], ct);

    /// <summary>The output of a git command without the line break at its end, or null when it failed, which is logged.</summary>
    private async Task<string?> RunAsync(string id, string folder, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        var result = await Git.ExecuteAsync(folder, arguments, ct).ConfigureAwait(false);
        if (result is { Code: 0 })
        {
            return result.Output.TrimEnd('\n');
        }

        var error = result?.Error.Trim().ReplaceLineEndings(" | ") ?? "it cannot be started";
        AgentLog.GitFailed(
            logger,
            id,
            arguments.First(static a => !a.StartsWith('-')),
            error.Length > MaxLoggedError ? error[..MaxLoggedError] : error);
        return null;
    }
}
