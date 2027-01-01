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
        Assert.False(State(manager, _a1).WorktreeKept);
        var worktree = _claude.StartedIn(_a1);
        Assert.Equal(_claude.Worktree(_a1), worktree);
        Assert.Equal(latest, StandIn.Git(worktree, "rev-parse", "HEAD"));
        Assert.Equal("", StandIn.Git(worktree, "status", "--porcelain"));
        Assert.Equal("first new", string.Join(" ", Files(worktree)));

        await manager.StopAsync(_a1, Ct);

        // The way that the manual gives to remove a worktree, which is the only trace of the session.
        StandIn.Git(_claude.Folder, "worktree", "remove", "--force", worktree);
        Assert.Equal(before, _claude.StateOfClone());
    }

    [Theory]
    [InlineData("stop", "stopped")]
    [InlineData("itself", "stopped")]
    [InlineData("failed", "failed")]
    [InlineData("reboot", "stopped")]
    public async Task A_worktree_stays_with_everything_in_it_however_its_session_ended(string end, string status)
    {
        const string Work = "echo x > first; echo x > new; " + GitAs + "commit -q --allow-empty -m work; git rev-parse HEAD > \"$root/commit\"\n";
        _claude.Behave(Work + (end is "failed" ? "exit 1" : StandIn.Ready));
        var manager = Manager();
        await manager.StartAsync(Request(_a1), Ct);
        if (end is "itself" or "reboot")
        {
            foreach (var pid in StandIn.Processes(_a1))
            {
                _ = Native.Kill(pid, Native.SigKill);
            }
        }

        if (end is "reboot")
        {
            manager = Manager();
            Assert.Empty(await manager.TakeOverAsync(Ct));
            Assert.Equal(_a1, Assert.Single(manager.ToStop([new RunningSession(_a1, null)])));
        }

        await manager.StopAsync(_a1, Ct);

        var worktree = _claude.Worktree(_a1);
        Assert.Equal(status, State(manager, _a1).Status);
        Assert.True(State(manager, _a1).WorktreeKept);
        Assert.Equal("first new", string.Join(" ", Files(worktree)));
        Assert.Equal("x\n", await File.ReadAllTextAsync(Path.Combine(worktree, "first"), Ct));
        Assert.Equal(await File.ReadAllTextAsync(Path.Combine(Path.GetDirectoryName(_claude.Claude)!, "commit"), Ct), StandIn.Git(worktree, "rev-parse", "HEAD") + "\n");
        Assert.DoesNotContain("/", State(manager, _a1).Error ?? "", StringComparison.Ordinal);
        Assert.Contains(_log.Lines, l => l.Contains(worktree, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_ended_session_whose_worktree_the_user_removed_says_so()
    {
        var manager = Manager();
        await manager.StartAsync(Request(_a1), Ct);
        StandIn.Git(_claude.Folder, "worktree", "remove", "--force", _claude.Worktree(_a1));

        await manager.StopAsync(_a1, Ct);

        Assert.Equal("stopped", State(manager, _a1).Status);
        Assert.False(State(manager, _a1).WorktreeKept);
    }

    [Fact]
    public async Task A_stop_just_after_the_worktree_was_made_keeps_claude_from_starting()
    {
        // git has ended, and what its hook left behind keeps its output open, so the agent waits a second for the rest.
        _claude.Hook("post-checkout", "(sleep 0.3; touch \"$root/hook-runs\"; sleep 3) &");
        var manager = Manager();
        var start = manager.StartAsync(Request(_a1), Ct);
        await UntilHookRunsAsync();

        await manager.StopAsync(_a1, Ct);
        await start;

        Assert.Equal("stopped", State(manager, _a1).Status);
        Assert.Equal(Directory.Exists(_claude.Worktree(_a1)), State(manager, _a1).WorktreeKept);
        Assert.False(_claude.WasStarted(_a1));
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
    }

    [Fact]
    public async Task A_session_has_its_whole_time_for_a_worktree_once_it_is_its_turn()
    {
        _claude.Hook("post-checkout", "sleep 2");
        var manager = Manager(timings: StandIn.Timings with { Worktree = TimeSpan.FromSeconds(5) });
        string[] ids = [.. Enumerable.Range(0, 4).Select(static _ => StandIn.NewId())];

        // The last one waits longer than making a worktree may take.
        await Task.WhenAll(ids.Select(id => manager.StartAsync(Request(id), Ct)));

        Assert.All(ids, id => Assert.Null(State(manager, id).Error));
        Assert.All(ids, id => Assert.Equal("running", State(manager, id).Status));
    }

    [Fact]
    public async Task The_folder_of_the_agent_is_private_when_the_first_start_makes_it()
    {
        Assert.False(Directory.Exists(_claude.Paths.State));

        await Manager().StartAsync(Request(_a1), Ct);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_claude.Paths.State));
    }

    [Theory]
    [InlineData("hook", "git could not make a worktree")]
    [InlineData("folder", "is not on the default branch")]
    [InlineData("slow", "took too long")]
    public async Task A_worktree_that_cannot_be_made_fails_the_start_and_leaves_nothing_behind(string cause, string reason)
    {
        var folder = _claude.Folder;
        switch (cause)
        {
            case "hook":
                _claude.Hook("post-checkout", "exit 1");
                break;
            case "slow":
                _claude.Hook("post-checkout", "exec sleep 600");
                break;
            default:
                folder = Directory.CreateDirectory(Path.Combine(folder, "only-here")).FullName;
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

    [Theory]
    [InlineData(true, "could not be fetched")]
    [InlineData(false, "is not in a git clone")]
    public async Task A_remote_or_a_clone_that_went_away_after_the_check_is_the_reason(bool clone, string reason)
    {
        Directory.Delete(_claude.Origin, recursive: true);

        var made = await NewWorktrees().CreateAsync(_a1, "app", clone ? _claude.Folder : _claude.Plain, Ct);

        Assert.Contains(reason, made.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("/", made.Error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_claude.Worktree(_a1)));
    }

    [Fact]
    public async Task A_stop_while_the_worktree_is_made_wins_and_leaves_nothing_behind()
    {
        _claude.Hook("post-checkout", "touch \"$root/hook-runs\"; exec sleep 600");
        var before = _claude.StateOfClone();
        var manager = Manager();
        var start = manager.StartAsync(Request(_a1), Ct);
        await UntilHookRunsAsync();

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

    private async Task UntilHookRunsAsync()
    {
        while (!File.Exists(Path.Combine(Path.GetDirectoryName(_claude.Claude)!, "hook-runs")))
        {
            await Task.Delay(20, Ct);
        }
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
        settings = folder is null ? settings : settings with { Folders = new Dictionary<string, string>(StringComparer.Ordinal) { ["app"] = folder } };
        return new(
            settings,
            _claude.Paths,
            timings ?? StandIn.Timings,
            new Tmux(_claude.Paths),
            _claude.Check(settings, timings),
            NewWorktrees(timings),
            NullLogger<SessionManager>.Instance);
    }
}
