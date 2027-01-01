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

    /// <summary>
    /// What comes behind the name of a worktree for the file that is there while it is made or removed. It says that
    /// nothing in the worktree is worth keeping, so when the agent ends halfway a next run can finish the removal. It
    /// holds the git folder of the clone.
    /// </summary>
    private const string EmptySuffix = ".empty";

    private const int MaxLoggedError = 1000;

    /// <summary>
    /// One at a time per clone. Two fetches next to each other can want the same lock of git, and making or removing a
    /// worktree reads what git has of every other one, which may be half written.
    /// </summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _clones = new(StringComparer.Ordinal);

    /// <summary>The sessions whose worktree is there, or is half made or half removed, and that the server was not told about yet.</summary>
    public IReadOnlyList<string> Unsettled()
    {
        if (!Directory.Exists(paths.Worktrees))
        {
            return [];
        }

        // The user removed these worktrees.
        foreach (var kept in Ids(Directory.EnumerateFiles(paths.Worktrees, "*" + KeptSuffix)).Where(id => !Directory.Exists(PathOf(id))).ToArray())
        {
            ForgetKept(kept);
        }

        return
        [
            .. Ids(Directory.EnumerateDirectories(paths.Worktrees)).Where(id => !File.Exists(PathOf(id) + KeptSuffix))
                .Union(Ids(Directory.EnumerateFiles(paths.Worktrees, "*" + EmptySuffix)), StringComparer.Ordinal),
        ];
    }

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

            var gate = GateOf(common);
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
    /// or a commit that is not on a branch. True when it stays, also when git cannot tell.
    /// </summary>
    public async Task<bool> SettleAsync(string id, CancellationToken ct)
    {
        var path = PathOf(id);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timings.Worktree);
        try
        {
            if (File.Exists(path + EmptySuffix))
            {
                await DiscardAsync(id, await File.ReadAllTextAsync(path + EmptySuffix, deadline.Token).ConfigureAwait(false)).ConfigureAwait(false);
            }
            else if (Directory.Exists(path)
                && await CommonFolderAsync(id, path, deadline.Token).ConfigureAwait(false) is { } common
                && await HoldsNothingAsync(id, path, common, deadline.Token).ConfigureAwait(false))
            {
                await RemoveAsync(id, common, path, deadline.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // It took too long, so what is left stays.
        }

        if (Keep(id))
        {
            return true;
        }

        ForgetKept(id);
        return false;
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
        try
        {
            if (Directory.Exists(PathOf(id)))
            {
                File.WriteAllText(PathOf(id) + KeptSuffix, "");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Then the next run tells the server once more.
            AgentLog.WorktreeNotMarked(logger, id, e.Message);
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
        await File.WriteAllTextAsync(path + EmptySuffix, common, ct).ConfigureAwait(false);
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

            File.Delete(path + EmptySuffix);
            error = null;
            return Result<string, string>.Success(start);
        }
        finally
        {
            if (error is not null)
            {
                await DiscardAsync(id, common).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Removes a worktree that holds nothing. Not forced, so git looks once more. Once this has begun it does not end with
    /// the agent, and the file with <see cref="EmptySuffix"/> lets a next run finish it if it must.
    /// </summary>
    private async Task RemoveAsync(string id, string common, string path, CancellationToken ct)
    {
        var gate = GateOf(common);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await File.WriteAllTextAsync(path + EmptySuffix, common, ct).ConfigureAwait(false);
            using var deadline = new CancellationTokenSource(timings.Worktree);
            try
            {
                await RunAsync(id, paths.Worktrees, ["--git-dir=" + common, "worktree", "remove", path], deadline.Token).ConfigureAwait(false);

                // Also when git refused: then it saw something that is worth keeping after all.
                File.Delete(path + EmptySuffix);
            }
            catch (OperationCanceledException)
            {
                // It is half removed, and the next run goes on with it.
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Takes away what there is of a worktree that was half made or half removed. Nothing in it is worth keeping, so this
    /// is the only place that forces a removal. It also runs when the start was cancelled.
    /// </summary>
    private async Task DiscardAsync(string id, string common)
    {
        var path = PathOf(id);
        using var deadline = new CancellationTokenSource(timings.Worktree);
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }

            // Twice, because git locks a worktree while it makes it. It may not know this one at all, or not any more.
            if (Directory.Exists(common))
            {
                await RunAsync(id, paths.Worktrees, ["--git-dir=" + common, "worktree", "remove", "--force", "--force", path], deadline.Token).ConfigureAwait(false);
            }

            File.Delete(path + EmptySuffix);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            AgentLog.GitFailed(logger, id, "worktree remove", e.Message);
        }
    }

    /// <summary>
    /// Whether nothing would be lost with the worktree. It must be one that the agent made, which the ref of its start
    /// shows: without that ref git cannot answer the last question.
    /// </summary>
    private async Task<bool> HoldsNothingAsync(string id, string path, string common, CancellationToken ct) =>
        await RunAsync(id, path, ["rev-parse", "--show-toplevel"], ct).ConfigureAwait(false) is { } top
        && string.Equals(top, Native.RealPath(path), StringComparison.Ordinal)
        && await RunAsync(id, path, ["status", "--porcelain", "--untracked-files=normal", "--ignore-submodules=none"], ct).ConfigureAwait(false) is ""
        && !await HasSubmodulesAsync(id, path, ct).ConfigureAwait(false)
        && !await HasWorktreeInsideAsync(id, path, common, ct).ConfigureAwait(false)
        && await CommitsAsync(id, path, ct).ConfigureAwait(false) is { } commits
        && await RunAsync(id, path, ["rev-list", "--max-count=1", .. commits, "--not", "--branches", "--remotes", StartRef], ct).ConfigureAwait(false) is "";

    /// <summary>
    /// The last commit, and every commit that was left for another one or a branch: one that was made on no branch is
    /// then only in the log that goes with the worktree. A commit that was replaced, by an amend, a rebase or a reset, was
    /// given up on purpose and does not count. Null when there is no such log.
    /// </summary>
    private async Task<IReadOnlyList<string>?> CommitsAsync(string id, string path, CancellationToken ct)
    {
        if (await RunAsync(id, path, ["reflog", "show", "--format=%H %gs", "HEAD"], ct).ConfigureAwait(false) is not { Length: > 0 } log)
        {
            return null;
        }

        // The newest first, each with the commit it led to. The one it came from is that of the line below it.
        var lines = log.Split('\n').Select(static l => l.Split(' ', 2)).ToArray();
        return
        [
            .. lines.Zip(lines.Skip(1)).Where(static l => l.First[^1].StartsWith("checkout:", StringComparison.Ordinal)).Select(static l => l.Second[0])
                .Prepend("HEAD").Distinct(StringComparer.Ordinal),
        ];
    }

    /// <summary>Whether submodules were checked out in the worktree. They can hold commits of their own, and git then refuses to remove it.</summary>
    private async Task<bool> HasSubmodulesAsync(string id, string path, CancellationToken ct) =>
        await RunAsync(id, path, ["rev-parse", "--path-format=absolute", "--git-path", "modules"], ct).ConfigureAwait(false) is not { } modules
        || Directory.Exists(modules);

    /// <summary>Whether the session made a worktree inside its own. In an ignored folder git would remove that with everything in it.</summary>
    private async Task<bool> HasWorktreeInsideAsync(string id, string path, string common, CancellationToken ct) =>
        await RunAsync(id, paths.Worktrees, ["--git-dir=" + common, "worktree", "list", "--porcelain"], ct).ConfigureAwait(false) is not { } list
        || list.Split('\n').Any(l => l.StartsWith("worktree " + Native.RealPath(path) + "/", StringComparison.Ordinal));

    private SemaphoreSlim GateOf(string common) => _clones.GetOrAdd(common, static _ => new SemaphoreSlim(1, 1));

    private static IEnumerable<string> Ids(IEnumerable<string> files) => files.Select(static f => Path.GetFileNameWithoutExtension(f));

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
