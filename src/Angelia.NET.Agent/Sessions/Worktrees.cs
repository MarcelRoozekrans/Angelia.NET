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
    /// What comes behind the name of a worktree for the file that is there while it is made. It holds the git folder of the
    /// clone. It goes before the session starts, so when a next run finds it, no session was ever in that worktree.
    /// </summary>
    private const string HalfMadeSuffix = ".making";

    /// <summary>
    /// What comes behind the name of a worktree once it is given up. The rename is a single step, so under its own name a
    /// worktree is untouched or gone, and only a folder with this name is ever deleted.
    /// </summary>
    private const string RemovedSuffix = ".removed";

    private const int MaxLoggedError = 1000;

    /// <summary>
    /// One at a time per clone. Two fetches next to each other can want the same lock of git, and making or removing a
    /// worktree reads what git has of every other one, which may be half written.
    /// </summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _clones = new(StringComparer.Ordinal);

    /// <summary>The sessions whose worktree is there, or is half made, and that the server was not told about yet.</summary>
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
            .. Directory.EnumerateDirectories(paths.Worktrees).Select(static d => Path.GetFileName(d))
                .Where(id => !id.Contains('.', StringComparison.Ordinal) && !File.Exists(PathOf(id) + KeptSuffix))
                .Union(Ids(Directory.EnumerateFiles(paths.Worktrees, "*" + HalfMadeSuffix)), StringComparer.Ordinal),
        ];
    }

    /// <summary>Deletes what an earlier run gave up and could not delete to the end.</summary>
    public async Task CleanUpAsync(CancellationToken ct)
    {
        if (!Directory.Exists(paths.Worktrees))
        {
            return;
        }

        foreach (var id in Ids(Directory.EnumerateDirectories(paths.Worktrees, "*" + RemovedSuffix)).ToArray())
        {
            // Without an answer git has forgotten the worktree already.
            var cleared = await CommonFolderAsync(id, PathOf(id) + RemovedSuffix, ct).ConfigureAwait(false) is not { } common
                || await InTurnAsync(common, () => ClearAsync(id, common), ct).ConfigureAwait(false);
            if (cleared)
            {
                await DeleteAsync(id).ConfigureAwait(false);
            }
        }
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
        var made = false;
        try
        {
            if (await CommonFolderAsync(id, folder, token).ConfigureAwait(false) is not { } common
                || await RunAsync(id, folder, ["rev-parse", "--show-prefix"], token).ConfigureAwait(false) is not { } prefix)
            {
                return Result<string, string>.Failure($"The folder '{key}' is not in a git clone, so the session cannot get a worktree of its own.");
            }

            var result = await InTurnAsync(
                common,
                deadline,
                async () => await FetchAsync(id, folder, token).ConfigureAwait(false) is { } commit
                    ? await AddAsync(id, key, folder, common, commit, prefix, token).ConfigureAwait(false)
                    : Result<string, string>.Failure(
                        $"The default branch of the remote 'origin' of the folder '{key}' could not be fetched. The log of the agent on the machine has what git said.")).ConfigureAwait(false);
            made = result.IsSuccess;
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Result<string, string>.Failure($"Making a worktree of the folder '{key}' took too long.");
        }
        finally
        {
            // What could not be taken out of the way is left to the next run.
            if (!made && !File.Exists(PathOf(id) + HalfMadeSuffix))
            {
                await DeleteAsync(id).ConfigureAwait(false);
            }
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
            if (File.Exists(path + HalfMadeSuffix))
            {
                var clone = await File.ReadAllTextAsync(path + HalfMadeSuffix, deadline.Token).ConfigureAwait(false);
                if (await InTurnAsync(clone, deadline, () => GiveUpAsync(id, clone)).ConfigureAwait(false))
                {
                    await DeleteAsync(id).ConfigureAwait(false);
                }

                // When that failed the next run tries again. There is nothing in it to look at.
                return false;
            }

            if (Directory.Exists(path)
                && await CommonFolderAsync(id, path, deadline.Token).ConfigureAwait(false) is { } common
                && await InTurnAsync(
                    common,
                    deadline,
                    async () => await HoldsNothingAsync(id, path, common, deadline.Token).ConfigureAwait(false) && await GiveUpAsync(id, common).ConfigureAwait(false)).ConfigureAwait(false))
            {
                await DeleteAsync(id).ConfigureAwait(false);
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

        paths.CreateWorktrees();
        await File.WriteAllTextAsync(path + HalfMadeSuffix, common, ct).ConfigureAwait(false);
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

            File.Delete(path + HalfMadeSuffix);
            error = null;
            return Result<string, string>.Success(start);
        }
        finally
        {
            if (error is not null)
            {
                await GiveUpAsync(id, common).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Takes a worktree out of the way, and lets git forget it. Called in turn, for one that was half made or that holds
    /// nothing. It does not end with the start that asked for it. False when it is not done, which is logged.
    /// </summary>
    private async Task<bool> GiveUpAsync(string id, string common)
    {
        var path = PathOf(id);
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Move(path, path + RemovedSuffix);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AgentLog.WorktreeNotRemoved(logger, id, e.Message);
            return false;
        }

        if (!await ClearAsync(id, common).ConfigureAwait(false))
        {
            return false;
        }

        File.Delete(path + HalfMadeSuffix);
        return true;
    }

    /// <summary>
    /// Lets git forget a worktree whose folder is not there any more. Forced twice, because git locks a worktree while it
    /// makes it. True when git does not know it any more, or never did.
    /// </summary>
    private async Task<bool> ClearAsync(string id, string common)
    {
        if (!Directory.Exists(common))
        {
            return true;
        }

        if (Directory.Exists(PathOf(id)))
        {
            return false;
        }

        using var deadline = new CancellationTokenSource(timings.Worktree);
        try
        {
            return await ForgetAsync(id, common, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// git can have found out about the new name, because it writes down the path of a worktree again when it runs in it.
    /// The folder is still there then, and holds nothing.
    /// </summary>
    private async Task<bool> ForgetAsync(string id, string common, CancellationToken ct)
    {
        foreach (var name in new[] { id, id + RemovedSuffix })
        {
            if (await EntryAsync(name, common, ct).ConfigureAwait(false) is not { } entry
                || (entry.Length > 0
                    && await RunAsync(id, paths.Worktrees, ["--git-dir=" + common, "worktree", "remove", "--force", "--force", RealPathOf(name)], ct)
                        .ConfigureAwait(false) is null))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Deletes the folder of a worktree that was given up. Large ones take a while, so nothing waits for its turn meanwhile.</summary>
    private async Task DeleteAsync(string id)
    {
        var removed = PathOf(id) + RemovedSuffix;
        try
        {
            if (Directory.Exists(removed))
            {
                await Task.Run(() => Directory.Delete(removed, recursive: true)).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Such as files that a container made as another user. The next run tries again.
            AgentLog.WorktreeNotRemoved(logger, id, e.Message);
        }
    }

    /// <summary>
    /// Whether nothing would be lost with the worktree. It must be one that the agent made, which the ref of its start
    /// shows: without that ref git cannot answer the last question.
    /// </summary>
    private async Task<bool> HoldsNothingAsync(string id, string path, string common, CancellationToken ct) =>
        await AskAsync(id, path, ["rev-parse", "--show-toplevel"], ct).ConfigureAwait(false) is { } top
        && string.Equals(top, Native.RealPath(path), StringComparison.Ordinal)
        && await IsCleanAsync(id, path, ct).ConfigureAwait(false)
        && !await HasAsync(id, path, "modules", ct).ConfigureAwait(false)
        && !await HasAsync(id, path, "rebase-merge", ct).ConfigureAwait(false)
        && !await HasAsync(id, path, "rebase-apply", ct).ConfigureAwait(false)
        && await EntryAsync(id, common, ct).ConfigureAwait(false) is { Length: > 0 } entry
        && !entry.Contains("\nlocked", StringComparison.Ordinal)
        && !await HasWorktreeInsideAsync(id, common, ct).ConfigureAwait(false)
        && await CommitsAsync(id, path, ct).ConfigureAwait(false) is { } commits
        && await AskAsync(id, path, ["rev-list", "--max-count=1", .. commits, "--not", "--branches", "--remotes", StartRef], ct).ConfigureAwait(false) is "";

    /// <summary>
    /// Whether there is no changed and no untracked file. git leaves out a folder that it may not open, such as one that a
    /// container made, and only warns about it, so a warning is no answer.
    /// </summary>
    private async Task<bool> IsCleanAsync(string id, string path, CancellationToken ct)
    {
        string[] question = ["status", "--porcelain", "--untracked-files=normal", "--ignore-submodules=none"];
        var result = await Git.ExecuteAsync(path, question, ct).ConfigureAwait(false);
        if (result is { Code: 0, Whole: true, Error: "" })
        {
            return result.Output.Length == 0;
        }

        Failed(id, question, result);
        return false;
    }

    /// <summary>
    /// The last commit, and every commit that the session left while it was on no branch: those are only in the log that
    /// goes with the worktree. A commit that it gave up itself, by an amend, a rebase, a reset or by deleting its branch,
    /// does not count. Null when there is no such log.
    /// </summary>
    private async Task<IReadOnlyList<string>?> CommitsAsync(string id, string path, CancellationToken ct)
    {
        if (await AskAsync(id, path, ["reflog", "show", "--format=%H %gs", "HEAD"], ct).ConfigureAwait(false) is not { } log)
        {
            return null;
        }

        if (await Git.ExecuteAsync(path, ["reflog", "exists", "HEAD"], ct).ConfigureAwait(false) is not { Code: 0 })
        {
            AgentLog.WorktreeWithoutLog(logger, id);
            return null;
        }

        return [.. HeadLog.LeftCommits(log).Prepend("HEAD").Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Whether git keeps this folder for the worktree. <c>modules</c> is there when submodules were checked out, which can
    /// hold commits of their own, and the others while a rebase is not finished, which knows commits that nothing else names.
    /// </summary>
    private async Task<bool> HasAsync(string id, string path, string name, CancellationToken ct) =>
        await AskAsync(id, path, ["rev-parse", "--path-format=absolute", "--git-path", name], ct).ConfigureAwait(false) is not { } folder
        || Directory.Exists(folder);

    /// <summary>Whether the session made a worktree inside its own. In an ignored folder nothing else would show that.</summary>
    private async Task<bool> HasWorktreeInsideAsync(string id, string common, CancellationToken ct) =>
        await ListAsync(id, common, ct).ConfigureAwait(false) is not { } list
        || list.Any(e => e.StartsWith("worktree " + RealPathOf(id) + "/", StringComparison.Ordinal));

    /// <summary>What git knows about the worktree, one thing on each line, empty when it does not know it, or null when it does not answer.</summary>
    private async Task<string?> EntryAsync(string id, string common, CancellationToken ct) =>
        await ListAsync(id, common, ct).ConfigureAwait(false) is { } list
            ? list.FirstOrDefault(e => e.StartsWith("worktree " + RealPathOf(id) + "\n", StringComparison.Ordinal)) ?? ""
            : null;

    private async Task<string[]?> ListAsync(string id, string common, CancellationToken ct) =>
        (await AskAsync(id, paths.Worktrees, ["--git-dir=" + common, "worktree", "list", "--porcelain"], ct).ConfigureAwait(false))?.Split("\n\n");

    /// <summary>The path as git writes it. The worktree itself does not have to be there.</summary>
    private string RealPathOf(string id) => Path.Combine(Native.RealPath(paths.Worktrees) ?? paths.Worktrees, id);

    /// <summary>
    /// Waits until nothing else works on the worktrees of this clone. The time of <paramref name="deadline"/> starts again
    /// when it is the turn of <paramref name="work"/>, so one that is slow does not fail the next. What holds the turn has a
    /// deadline of its own, so the wait ends.
    /// </summary>
    private async Task<T> InTurnAsync<T>(string common, CancellationTokenSource deadline, Func<Task<T>> work)
    {
        deadline.CancelAfter(Timeout.InfiniteTimeSpan);
        return await InTurnAsync(
            common,
            () =>
            {
                deadline.CancelAfter(timings.Worktree);
                return work();
            },
            deadline.Token).ConfigureAwait(false);
    }

    /// <summary>Waits until nothing else works on the worktrees of this clone.</summary>
    private async Task<T> InTurnAsync<T>(string common, Func<Task<T>> work, CancellationToken ct)
    {
        var gate = _clones.GetOrAdd(common, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private static IEnumerable<string> Ids(IEnumerable<string> files) => files.Select(static f => Path.GetFileNameWithoutExtension(f));

    private Task<string?> CommonFolderAsync(string id, string folder, CancellationToken ct) =>
        RunAsync(id, folder, ["rev-parse", "--path-format=absolute", "--git-common-dir"], ct);

    /// <summary>
    /// The whole answer of git to a question, or null. Here an empty answer means that nothing would be lost, so one that
    /// was not read to its end may not count.
    /// </summary>
    private async Task<string?> AskAsync(string id, string folder, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        var result = await Git.ExecuteAsync(folder, arguments, ct).ConfigureAwait(false);
        return result is { Code: 0, Whole: true } ? result.Output.TrimEnd('\n') : Failed(id, arguments, result);
    }

    /// <summary>The output of a git command without the line break at its end, or null when it failed, which is logged.</summary>
    private async Task<string?> RunAsync(string id, string folder, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        var result = await Git.ExecuteAsync(folder, arguments, ct).ConfigureAwait(false);
        if (result is { Code: 0 })
        {
            return result.Output.TrimEnd('\n');
        }

        return Failed(id, arguments, result);
    }

    private string? Failed(string id, IReadOnlyList<string> arguments, CommandResult? result)
    {
        var error = result?.Error.Trim().ReplaceLineEndings(" | ") ?? "it cannot be started";
        if (result is { Code: 0, Whole: false })
        {
            error = "its answer was not complete";
        }

        AgentLog.GitFailed(
            logger,
            id,
            arguments.First(static a => !a.StartsWith('-')),
            error.Length > MaxLoggedError ? error[..MaxLoggedError] : error);
        return null;
    }
}
