using Angelia.NET.Agent.Server;
using Angelia.NET.Agent.Sessions;
using Angelia.NET.Agent.Tests.Server;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Angelia.NET.Agent.Tests.Sessions;

/// <summary>The worktree of each session, with a real git, a real tmux and a stand-in for the <c>claude</c> command.</summary>
public sealed class WorktreeTests : IDisposable
{
    private const string GitAs = "git -c user.name=test -c user.email=test@example.com ";

    private readonly string _a1 = StandIn.NewId();
    private readonly string _a2 = StandIn.NewId();
    private readonly StandIn _claude = new();
    private readonly LogLines _log = new();
    private readonly LoggerFactory _logging;
    private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(60));

    public WorktreeTests() => _logging = new LoggerFactory([_log]);

    private CancellationToken Ct => _cts.Token;

    public void Dispose()
    {
        _logging.Dispose();
        _claude.Dispose();
        _cts.Dispose();
    }

    [Fact]
    public async Task A_session_starts_at_the_latest_default_branch_whatever_is_in_the_clone()
    {
        StandIn.Git(_claude.Folder, "switch", "--quiet", "--create", "mine");
        _claude.Commit("committed");
        await File.WriteAllTextAsync(Path.Combine(_claude.Folder, "staged"), "x", Ct);
        StandIn.Git(_claude.Folder, "add", "staged");
        await File.WriteAllTextAsync(Path.Combine(_claude.Folder, "first"), "changed", Ct);
        await File.WriteAllTextAsync(Path.Combine(_claude.Folder, "untracked"), "x", Ct);
        var latest = _claude.CommitToOrigin("new");
        var before = _claude.StateOfClone();
        var manager = Manager();

        await manager.StartAsync(Request(_a1), Ct);

        Assert.Equal("running", State(manager, _a1).Status);
        var worktree = _claude.StartedIn(_a1);
        Assert.Equal(_claude.Worktree(_a1), worktree);
        Assert.Equal(latest, StandIn.Git(worktree, "rev-parse", "HEAD"));
        Assert.Equal("", StandIn.Git(worktree, "status", "--porcelain"));
        Assert.Equal("first new", string.Join(" ", Files(worktree)));

        await manager.StopAsync(_a1, Ct);

        Assert.Equal(before, _claude.StateOfClone());
        Assert.False(Directory.Exists(worktree));
    }

    [Fact]
    public async Task A_folder_below_the_root_of_the_clone_is_that_folder_in_the_worktree()
    {
        _claude.CommitToOrigin("src/a part/code");
        StandIn.Git(_claude.Folder, "pull", "--quiet");
        var manager = Manager(folder: Path.Combine(_claude.Folder, "src", "a part"));

        await manager.StartAsync(Request(_a1), Ct);

        Assert.Null(State(manager, _a1).Error);
        Assert.Equal(Path.Combine(_claude.Worktree(_a1), "src", "a part"), _claude.StartedIn(_a1));
    }

    [Fact]
    public async Task Sessions_that_start_at_the_same_time_in_one_folder_each_get_a_worktree()
    {
        var latest = _claude.CommitToOrigin("new");
        var manager = Manager();
        string[] ids = [.. Enumerable.Range(0, 5).Select(static _ => StandIn.NewId())];

        await Task.WhenAll(ids.Select(id => manager.StartAsync(Request(id), Ct)));

        Assert.All(ids, id =>
        {
            Assert.Null(State(manager, id).Error);
            Assert.Equal("running", State(manager, id).Status);
            Assert.Equal(latest, StandIn.Git(_claude.StartedIn(id), "rev-parse", "HEAD"));
        });

        await Task.WhenAll(ids.Select(id => manager.StopAsync(id, Ct)));

        Assert.All(ids, id => Assert.False(State(manager, id).WorktreeKept));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_claude.Paths.Worktrees));
    }

    [Fact]
    public async Task A_session_has_its_whole_time_for_a_worktree_once_it_is_its_turn()
    {
        _claude.Hook("post-checkout", "sleep 2");
        var manager = Manager(timings: StandIn.Timings with { Worktree = TimeSpan.FromSeconds(5) });
        await manager.StartAsync(Request(_a1), Ct);
        string[] ids = [.. Enumerable.Range(0, 4).Select(static _ => StandIn.NewId())];

        // The last one waits longer than making a worktree may take, and so does the stop of the one that runs.
        var starts = ids.Select(id => manager.StartAsync(Request(id), Ct)).ToArray();
        await Task.Delay(500, Ct);
        await manager.StopAsync(_a1, Ct);
        await Task.WhenAll(starts);

        Assert.All(ids, id => Assert.Null(State(manager, id).Error));
        Assert.All(ids, id => Assert.Equal("running", State(manager, id).Status));
        Assert.False(State(manager, _a1).WorktreeKept);
        Assert.False(Directory.Exists(_claude.Worktree(_a1)));
    }

    [Fact]
    public async Task A_worktree_with_a_folder_that_git_cannot_look_into_stays()
    {
        _claude.Behave("mkdir data && touch data/file && chmod 000 data\n" + StandIn.Ready);
        var manager = Manager();
        await manager.StartAsync(Request(_a1), Ct);

        await manager.StopAsync(_a1, Ct);

        // So that the test can clean up.
        var data = Path.Combine(_claude.Worktree(_a1), "data");
        Assert.True(Directory.Exists(data));
        File.SetUnixFileMode(data, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Assert.True(State(manager, _a1).WorktreeKept);
        Assert.Contains(_log.Lines, static l => l.Contains("'data/'", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("true", false)]
    [InlineData("echo x > ignored.log", false)]
    [InlineData("git switch -q -c done && echo x > new && git add new && " + GitAs + "commit -q -m x", false)]
    [InlineData("echo x > new && git add new && " + GitAs + "commit -q -m x && git push -q origin HEAD:refs/heads/done", false)]
    [InlineData("echo x > new", true)]
    [InlineData("echo x > first", true)]
    [InlineData("rm first", true)]
    [InlineData("echo x > new && git add new", true)]
    [InlineData("echo x > new && git add new && " + GitAs + "commit -q -m x", true)]
    [InlineData("git switch -q -c done && echo x > new", true)]
    [InlineData("rm .git", true)]
    [InlineData("echo x > new && git add new && " + GitAs + "commit -q -m x && git switch -q -c done origin/main", true)]
    [InlineData("git switch -q -c done && echo x > new && git add new && " + GitAs + "commit -q -m x && " + GitAs + "commit -q --amend -m y && git checkout -q --detach origin/main", true)]
    [InlineData("git switch -q -c merged && echo x > new && git add new && " + GitAs + "commit -q -m x && git switch -q -c done origin/main && git branch -q -D merged", true)]
    [InlineData("echo x > new && git add new && " + GitAs + "commit -q -m x && git branch done origin/main && " + GitAs + "rebase -q origin/main done", true)]
    [InlineData("git branch done && " + GitAs + "commit-tree -p HEAD -m y HEAD^{tree} > up.log && echo x > new && git add new && " + GitAs + "commit -q -m x && " + GitAs + "rebase -q $(cat up.log) done", true)]
    [InlineData("git switch -q -c done && echo x > new && git add new && " + GitAs + "commit -q -m x && up=$(" + GitAs + "commit-tree -p HEAD~ -m y HEAD~^{tree}) && " + GitAs + "rebase -q $up", true)]
    [InlineData("git switch -q -c done && echo x > new && git add new && " + GitAs + "commit -q -m x && GIT_SEQUENCE_EDITOR='sed -i s/^pick/edit/' " + GitAs + "rebase -q -i --no-ff HEAD~", true)]
    [InlineData("git -c protocol.file.allow=always submodule --quiet add \"$(git remote get-url origin)\" sub && " + GitAs + "commit -q -m x && git push -q origin HEAD:refs/heads/done", true)]
    [InlineData("git worktree lock .", true)]
    [InlineData("echo x > new && git add new && " + GitAs + "commit -q -m x && git switch -q -c merged && git switch -q -c done origin/main && git branch -q -D merged", true)]
    [InlineData("git branch done && git switch -q --detach done && echo x > new && git add new && " + GitAs + "commit -q -m x && " + GitAs + "rebase -q origin/main done", true)]
    [InlineData("echo x > new && git add new && " + GitAs + "commit -q -m x && git push -q origin HEAD:refs/heads/done && git checkout -q --detach origin/main", false)]
    [InlineData("git reflog expire --expire=now HEAD", true)]
    [InlineData("git gc -q && echo x > new && git add new && " + GitAs + "commit -q -m x && git checkout -q --detach origin/main && git -c gc.reflogExpireUnreachable=now gc -q", true)]
    [InlineData("echo x > new && git add new && " + GitAs + "commit -q -m x && git checkout -q --detach origin/main && git reflog expire --expire-unreachable=now HEAD", true)]
    [InlineData("git update-index --assume-unchanged first && echo x > first", true)]
    [InlineData("git update-index --skip-worktree first && echo x > first", true)]
    [InlineData("git update-index --skip-worktree first && rm first", true)]
    [InlineData("git worktree add -q --detach ignored.log", true)]
    [InlineData("git update-ref -d refs/worktree/angelia-start", true)]
    [InlineData("git config status.showUntrackedFiles no && echo x > new", true)]
    public async Task A_worktree_stays_only_when_something_in_it_would_be_lost(string work, bool kept)
    {
        await File.WriteAllTextAsync(Path.Combine(_claude.Folder, ".git", "info", "exclude"), "*.log\n", Ct);
        var manager = Manager();
        foreach (var (id, end) in new[] { (_a1, StandIn.Ready), (_a2, "exit 1") })
        {
            // The second is a start that failed after the same work.
            _claude.Behave($"({work.Replace("done", id, StringComparison.Ordinal)}) || touch \"$root/work-failed\"\n{end}");
            await manager.StartAsync(Request(id), Ct);
            await manager.StopAsync(id, Ct);

            Assert.Equal(kept, State(manager, id).WorktreeKept);
            Assert.Equal(kept, Directory.Exists(_claude.Worktree(id)));
            Assert.Equal(kept, _log.Lines.Any(l => l.Contains(_claude.Worktree(id), StringComparison.Ordinal)));
            Assert.DoesNotContain("/", State(manager, id).Error ?? "", StringComparison.Ordinal);
            if (work.Contains("switch", StringComparison.Ordinal))
            {
                Assert.Contains(id, StandIn.Git(_claude.Folder, "branch", "--list", id), StringComparison.Ordinal);
            }
        }

        Assert.Equal("failed", State(manager, _a2).Status);
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_claude.Claude)!, "work-failed")));
    }

    [Theory]
    [InlineData("true", false)]
    [InlineData("mkdir out && echo x > out/file", true)]
    [InlineData("git config sparse.expectFilesOutsideOfPatterns true && mkdir out && echo x > out/file", true)]
    public async Task A_file_that_a_sparse_checkout_leaves_out_does_not_keep_a_worktree_and_an_edit_of_it_does(string work, bool kept)
    {
        _claude.CommitToOrigin("in/file", "out/file");
        StandIn.Git(_claude.Folder, "pull", "--quiet");
        StandIn.Git(_claude.Folder, "sparse-checkout", "set", "in");
        _claude.Behave(work + "\n" + StandIn.Ready);
        var manager = Manager();
        await manager.StartAsync(Request(_a1), Ct);
        Assert.Equal(kept, File.Exists(Path.Combine(_claude.Worktree(_a1), "out", "file")));

        await manager.StopAsync(_a1, Ct);

        Assert.Equal(kept, State(manager, _a1).WorktreeKept);
    }

    [Fact]
    public async Task A_worktree_stays_when_a_process_that_could_not_be_ended_may_use_it_also_for_the_next_run()
    {
        var manager = Manager();
        await manager.StartAsync(Request(_a1), Ct);

        // What the launcher leaves behind then. A test cannot make a process that it may not end.
        var left = Path.Combine(_claude.Paths.State, _a1 + ".launch" + Launcher.LeftSuffix);
        await File.WriteAllTextAsync(left, "", Ct);
        await manager.StopAsync(_a1, Ct);
        Assert.Equal("stopped", State(manager, _a1).Status);
        Assert.True(State(manager, _a1).WorktreeKept);

        var next = Manager();
        Assert.Equal(_a1, Assert.Single(next.LeftBehind()));
        await next.StopAsync(_a1, Ct);
        Assert.True(State(next, _a1).WorktreeKept);

        next.Forget(Assert.Single(next.Sessions));
        Assert.Empty(Manager().LeftBehind());
        Assert.False(File.Exists(left));
        Assert.True(Directory.Exists(_claude.Worktree(_a1)));
    }

    [Fact]
    public async Task A_worktree_stays_when_the_log_of_git_cannot_be_read()
    {
        _claude.Behave("chmod 000 \"$(git rev-parse --git-path logs/HEAD)\"\n" + StandIn.Ready);
        var manager = Manager();
        await manager.StartAsync(Request(_a1), Ct);

        await manager.StopAsync(_a1, Ct);

        Assert.Equal("stopped", State(manager, _a1).Status);
        Assert.True(State(manager, _a1).WorktreeKept);
    }

    [Fact]
    public async Task A_signed_commit_does_not_keep_a_worktree_when_git_shows_signatures()
    {
        // A commit with a signature that says nothing, which is enough for git to write about it.
        var signed = Path.Combine(Path.GetDirectoryName(_claude.Folder)!, "signed");
        var parts = StandIn.Git(_claude.Folder, "cat-file", "commit", "HEAD").Split("\n\n", 2);
        await File.WriteAllTextAsync(signed, $"{parts[0]}\ngpgsig -----BEGIN PGP SIGNATURE-----\n \n x\n -----END PGP SIGNATURE-----\n\n{parts[1]}\n", Ct);
        var commit = StandIn.Git(_claude.Folder, "hash-object", "-t", "commit", "-w", signed);
        StandIn.Git(_claude.Folder, "push", "--quiet", "--force", "origin", commit + ":refs/heads/main");
        StandIn.Git(_claude.Folder, "config", "log.showSignature", "true");
        var manager = Manager();
        await manager.StartAsync(Request(_a1), Ct);
        Assert.Equal(commit, StandIn.Git(_claude.Worktree(_a1), "rev-parse", "HEAD"));

        await manager.StopAsync(_a1, Ct);

        Assert.False(State(manager, _a1).WorktreeKept);
    }

    [Fact]
    public async Task A_worktree_that_git_cannot_be_asked_about_is_not_deleted_before_git_has_forgotten_it()
    {
        var before = _claude.StateOfClone();
        StandIn.Git(_claude.Folder, "worktree", "add", "--quiet", "--detach", _claude.Worktree(_a1));
        var removed = _claude.Worktree(_a1) + ".removed";
        Directory.Move(_claude.Worktree(_a1), removed);
        var config = Path.Combine(_claude.Folder, ".git", "config");
        var right = await File.ReadAllTextAsync(config, Ct);

        await File.WriteAllTextAsync(config, "[broken", Ct);
        await NewWorktrees().CleanUpAsync(Ct);
        Assert.True(Directory.Exists(removed));

        await File.WriteAllTextAsync(config, right, Ct);
        await NewWorktrees().CleanUpAsync(Ct);
        Assert.Equal(before, _claude.StateOfClone());

        // And one that git forgot, whose folder was not deleted to its end.
        StandIn.Git(_claude.Folder, "worktree", "add", "--quiet", "--detach", _claude.Worktree(_a1));
        Directory.Move(_claude.Worktree(_a1), removed);
        StandIn.Git(_claude.Folder, "worktree", "prune");
        await NewWorktrees().CleanUpAsync(Ct);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_claude.Paths.Worktrees));
    }

    [Fact]
    public async Task A_worktree_stays_when_git_keeps_no_log_and_the_log_of_the_agent_names_the_setting()
    {
        StandIn.Git(_claude.Folder, "config", "core.logAllRefUpdates", "false");
        var manager = Manager();
        await manager.StartAsync(Request(_a1), Ct);

        await manager.StopAsync(_a1, Ct);

        Assert.True(State(manager, _a1).WorktreeKept);
        Assert.Contains(_log.Lines, l => l.Contains("core.logAllRefUpdates", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_folder_of_the_agent_is_private_when_the_first_start_makes_it()
    {
        Assert.False(Directory.Exists(_claude.Paths.State));

        await Manager().StartAsync(Request(_a1), Ct);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_claude.Paths.State));
    }

    [Theory]
    [InlineData("remote", "could not be fetched")]
    [InlineData("hook", "git could not make a worktree")]
    [InlineData("folder", "is not on the default branch")]
    [InlineData("plain", "is not in a git clone")]
    [InlineData("slow", "took too long")]
    public async Task A_worktree_that_cannot_be_made_fails_the_start_and_leaves_nothing_behind(string cause, string reason)
    {
        var folder = _claude.Folder;
        switch (cause)
        {
            case "remote":
                Directory.Delete(_claude.Origin, recursive: true);
                break;
            case "hook":
                _claude.Hook("post-checkout", "exit 1");
                break;
            case "slow":
                _claude.Hook("post-checkout", "exec sleep 600");
                break;
            case "folder":
                folder = Directory.CreateDirectory(Path.Combine(folder, "only-here")).FullName;
                break;
            default:
                folder = _claude.Plain;
                _claude.Trust(folder);
                break;
        }

        var before = _claude.StateOfClone();
        var manager = Manager(folder, cause is "slow" ? StandIn.Timings with { Worktree = TimeSpan.FromSeconds(2) } : null);

        await manager.StartAsync(Request(_a1), Ct);

        var state = State(manager, _a1);
        Assert.Equal("failed", state.Status);
        Assert.Contains(reason, state.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("/", state.Error, StringComparison.Ordinal);
        Assert.False(state.WorktreeKept);
        Assert.False(_claude.WasStarted(_a1));
        Assert.Equal(before, _claude.StateOfClone());
        Assert.False(Directory.Exists(_claude.Worktree(_a1)));
    }

    [Fact]
    public async Task A_stop_while_the_worktree_is_made_wins_and_leaves_nothing_behind()
    {
        _claude.Hook("post-checkout", "touch \"$root/hook-runs\"; exec sleep 600");
        var before = _claude.StateOfClone();
        var manager = Manager();
        var start = manager.StartAsync(Request(_a1), Ct);
        while (!File.Exists(Path.Combine(Path.GetDirectoryName(_claude.Claude)!, "hook-runs")))
        {
            await Task.Delay(20, Ct);
        }

        await manager.StopAsync(_a1, Ct);
        await start;

        Assert.Equal(new SessionReport("stopped"), State(manager, _a1));
        Assert.False(_claude.WasStarted(_a1));
        Assert.False(Directory.Exists(_claude.Worktree(_a1)));
        Assert.Equal(before, _claude.StateOfClone());
    }

    [Fact]
    public async Task The_hooks_of_a_folder_that_is_not_trusted_do_not_run()
    {
        _claude.Hook("post-checkout", "touch \"$root/hook-runs\"");
        _claude.Trust();

        await Manager().StartAsync(Request(_a1), Ct);

        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_claude.Claude)!, "hook-runs")));
    }

    [Fact]
    public async Task What_the_agent_did_not_make_stays()
    {
        var other = Directory.CreateDirectory(_claude.Worktree(_a1)).FullName;
        await File.WriteAllTextAsync(Path.Combine(other, "mine"), "", Ct);
        var manager = Manager();

        await manager.StartAsync(Request(_a1), Ct);

        Assert.Equal("failed", State(manager, _a1).Status);
        Assert.True(File.Exists(Path.Combine(other, "mine")));
    }

    [Fact]
    public async Task A_worktree_of_the_user_in_the_folder_of_the_agent_stays()
    {
        StandIn.Git(_claude.Folder, "worktree", "add", "--quiet", "-b", "mine", _claude.Worktree(_a1));
        var manager = Manager();

        await manager.StartAsync(Request(_a1), Ct);
        await manager.StopAsync(_a1, Ct);

        Assert.Equal("failed", State(manager, _a1).Status);
        Assert.True(File.Exists(Path.Combine(_claude.Worktree(_a1), "first")));
    }

    [Fact]
    public async Task What_was_cut_off_is_finished_by_the_next_run()
    {
        var before = _claude.StateOfClone();
        var removed = StandIn.NewId();
        foreach (var id in new[] { _a1, _a2, removed })
        {
            StandIn.Git(_claude.Folder, "worktree", "add", "--quiet", "--detach", _claude.Worktree(id));
        }

        // Two that were being made, one of which only git still knows, and one that was being removed.
        await File.WriteAllTextAsync(_claude.Worktree(_a1) + ".making", Path.Combine(_claude.Folder, ".git"), Ct);
        File.Delete(Path.Combine(_claude.Worktree(_a1), ".git"));
        StandIn.Git(_claude.Folder, "worktree", "lock", _claude.Worktree(_a2));
        await File.WriteAllTextAsync(_claude.Worktree(_a2) + ".making", Path.Combine(_claude.Folder, ".git"), Ct);
        Directory.Delete(_claude.Worktree(_a2), recursive: true);
        Directory.Move(_claude.Worktree(removed), _claude.Worktree(removed) + ".removed");


        // git writes the path of a worktree down again once that is a day old.
        File.SetLastWriteTimeUtc(Path.Combine(_claude.Folder, ".git", "worktrees", removed, "gitdir"), DateTime.UtcNow.AddDays(-3));
        var manager = Manager();
        Assert.Equal(string.Join(' ', new[] { _a1, _a2 }.Order(StringComparer.Ordinal)), string.Join(' ', manager.LeftBehind().Order(StringComparer.Ordinal)));

        await NewWorktrees().CleanUpAsync(Ct);
        foreach (var id in manager.LeftBehind())
        {
            await manager.StopAsync(id, Ct);
            Assert.False(State(manager, id).WorktreeKept);
        }

        Assert.Equal(before, _claude.StateOfClone());
        Assert.Empty(Directory.EnumerateFileSystemEntries(_claude.Paths.Worktrees));
    }

    [Fact]
    public async Task A_worktree_that_cannot_be_deleted_is_out_of_the_way_and_is_tried_again()
    {
        await File.WriteAllTextAsync(Path.Combine(_claude.Folder, ".git", "info", "exclude"), "*.log\n", Ct);
        _claude.Behave("mkdir x.log && touch x.log/file && chmod 500 x.log\n" + StandIn.Ready);
        var before = _claude.StateOfClone();
        var manager = Manager();
        await manager.StartAsync(Request(_a1), Ct);

        await manager.StopAsync(_a1, Ct);

        var rest = Path.Combine(_claude.Worktree(_a1) + ".removed", "x.log");
        Assert.Equal(new SessionReport("stopped", "https://claude.ai/code/session_test"), State(manager, _a1));
        Assert.Equal(before, _claude.StateOfClone());
        Assert.True(Directory.Exists(rest));
        Assert.Empty(manager.LeftBehind());

        File.SetUnixFileMode(rest, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        await NewWorktrees().CleanUpAsync(Ct);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_claude.Paths.Worktrees));
    }

    [Fact]
    public async Task What_was_written_down_about_a_worktree_goes_with_it_and_may_fail()
    {
        _claude.Behave("echo x > new\n" + StandIn.Ready);
        var manager = Manager();
        await manager.StartAsync(Request(_a1), Ct);
        await manager.StopAsync(_a1, Ct);
        var session = Assert.Single(manager.Sessions);
        var kept = _claude.Worktree(_a1) + ".kept";

        // Something is in the way, so it cannot be written.
        Directory.CreateDirectory(kept);
        manager.Forget(session);
        Assert.Contains(_log.Lines, static l => l.Contains("cannot be written down", StringComparison.Ordinal));
        Directory.Delete(kept);

        manager.Forget(session);
        Assert.True(File.Exists(kept));
        Assert.Empty(manager.LeftBehind());

        StandIn.Git(_claude.Folder, "worktree", "remove", "--force", _claude.Worktree(_a1));
        Assert.Empty(manager.LeftBehind());
        Assert.False(File.Exists(kept));
    }

    private static string[] Files(string folder) =>
        [.. Directory.EnumerateFiles(folder).Select(static f => Path.GetFileName(f)).Where(static f => !string.Equals(f, ".git", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

    private static SpawnRequest Request(string id) => new(id, "app", "x", "g", null, "session-" + id);

    private static SessionReport State(SessionManager manager, string id) =>
        Assert.Single(manager.Sessions, s => string.Equals(s.Id, id, StringComparison.Ordinal)).State;

    private Worktrees NewWorktrees(SessionTimings? timings = null) => new(_claude.Paths, timings ?? StandIn.Timings, _logging.CreateLogger<Worktrees>());

    private SessionManager Manager(string? folder = null, SessionTimings? timings = null)
    {
        var settings = _claude.Settings(maxSessions: 5);
        return new(
            folder is null ? settings : settings with { Folders = new Dictionary<string, string>(StringComparer.Ordinal) { ["app"] = folder } },
            _claude.Paths,
            timings ?? StandIn.Timings,
            new Tmux(_claude.Paths),
            new FolderTrust(_claude.Paths),
            NewWorktrees(timings),
            NullLogger<SessionManager>.Instance);
    }
}
