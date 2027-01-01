using System.Collections.Concurrent;
using Angelia.NET.Agent.Configuration;
using Microsoft.Extensions.Logging;
using ZeroAlloc.Results;

namespace Angelia.NET.Agent.Sessions;

/// <summary>
/// The git worktree of each session, in a folder of the agent with the id of the session as its name. Sessions do not
/// touch the clone, so they cannot get in each other's way or in that of the user. A worktree stays after its session: the
/// agent cannot tell for certain that nothing in it is still needed. Only one that it could not finish is cleared away,
/// because no session was ever in it.
/// </summary>
internal sealed class Worktrees(AgentPaths paths, SessionTimings timings, ILogger<Worktrees> logger)
{
    private const int MaxLoggedError = 1000;

    /// <summary>
    /// One at a time per clone. Two fetches next to each other can want the same lock of git, and making a worktree reads
    /// what git has of every other one, which may be half written.
    /// </summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _clones = new(StringComparer.Ordinal);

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
        try
        {
            if (await RunAsync(id, folder, ["rev-parse", "--path-format=absolute", "--git-common-dir"], deadline.Token).ConfigureAwait(false) is not { } clone
                || await RunAsync(id, folder, ["rev-parse", "--show-prefix"], deadline.Token).ConfigureAwait(false) is not { } prefix)
            {
                return Result<string, string>.Failure($"The folder '{key}' is not in a git clone, so the session cannot get a worktree of its own.");
            }

            // The time starts again when it is the turn of this one, so one that is slow does not fail the next. Each has a
            // deadline of its own, so the wait ends.
            deadline.CancelAfter(Timeout.InfiniteTimeSpan);
            var gate = _clones.GetOrAdd(clone, static _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(deadline.Token).ConfigureAwait(false);
            try
            {
                deadline.CancelAfter(timings.Worktree);
                return await FetchAsync(id, folder, deadline.Token).ConfigureAwait(false) is { } commit
                    ? await AddAsync(id, key, folder, commit, prefix, deadline.Token).ConfigureAwait(false)
                    : Result<string, string>.Failure(
                        $"The default branch of the remote 'origin' of the folder '{key}' could not be fetched. The log of the agent on the machine has what git said.");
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

    /// <summary>Whether the worktree of a session that has ended is there. Its path goes to the log of this machine and nowhere else.</summary>
    public bool IsThere(string id)
    {
        var path = PathOf(id);
        if (!Directory.Exists(path))
        {
            return false;
        }

        AgentLog.WorktreeStays(logger, id, path);
        return true;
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

    private async Task<Result<string, string>> AddAsync(string id, string key, string folder, string commit, string prefix, CancellationToken ct)
    {
        var path = PathOf(id);
        if (Path.Exists(path))
        {
            // Whatever it is, it is not of this session, so it is not taken away either.
            return Result<string, string>.Failure("There is already a worktree for a session with this id.");
        }

        paths.CreateWorktrees();
        var made = false;
        try
        {
            if (await RunAsync(id, folder, ["worktree", "add", "--quiet", "--detach", path, commit], ct).ConfigureAwait(false) is null)
            {
                return Result<string, string>.Failure($"git could not make a worktree of the folder '{key}'. The log of the agent on the machine has what it said.");
            }

            var start = Path.TrimEndingDirectorySeparator(Path.Combine(path, prefix));
            made = Directory.Exists(start);
            return made
                ? Result<string, string>.Success(start)
                : Result<string, string>.Failure($"The folder '{key}' is not on the default branch of its remote 'origin'.");
        }
        finally
        {
            if (!made)
            {
                await ClearAsync(id, folder).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Clears away a worktree that could not be finished, before any session was in it. It does not end with the start that
    /// asked for it. git is told last, because it does not remove one whose files are only half there, and it is forced
    /// twice, because git locks a worktree while it makes it.
    /// </summary>
    private async Task ClearAsync(string id, string folder)
    {
        var path = PathOf(id);
        try
        {
            if (Directory.Exists(path))
            {
                await Task.Run(() => Directory.Delete(path, recursive: true)).ConfigureAwait(false);
            }

            // git knows the path without symbolic links, and cannot resolve one that is gone.
            using var deadline = new CancellationTokenSource(timings.Worktree);
            var known = Path.Combine(Native.RealPath(paths.Worktrees) ?? paths.Worktrees, id);
            await RunAsync(id, folder, ["worktree", "remove", "--force", "--force", known], deadline.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            AgentLog.WorktreeNotCleared(logger, id, path, e.Message);
        }
    }

    /// <summary>The output of a git command without the line break at its end, or null when it failed, which is logged.</summary>
    private async Task<string?> RunAsync(string id, string folder, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        var result = await Git.ExecuteAsync(folder, arguments, ct).ConfigureAwait(false);
        if (result is { Code: 0 })
        {
            return result.Output.TrimEnd('\n');
        }

        var error = result?.Error.Trim().ReplaceLineEndings(" | ") ?? "it cannot be started";
        AgentLog.GitFailed(logger, id, arguments[0], error.Length > MaxLoggedError ? error[..MaxLoggedError] : error);
        return null;
    }
}
