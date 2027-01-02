using System.Globalization;
using System.Net.Sockets;
using Angelia.NET.Agent.Configuration;
using Angelia.NET.Agent.Server;
using Angelia.NET.Agent.Sessions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Angelia.NET.Agent.Tests.Sessions;

/// <summary>Starting and stopping, with a real tmux and a stand-in for the <c>claude</c> command.</summary>
public sealed class SessionManagerTests : IDisposable
{
    private readonly string _a1 = StandIn.NewId();
    private readonly string _a2 = StandIn.NewId();
    private readonly string _a3 = StandIn.NewId();
    private readonly string _c1 = StandIn.NewId();
    private readonly string _c2 = StandIn.NewId();
    private readonly StandIn _claude = new();
    private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(60));

    private CancellationToken Ct => _cts.Token;

    public void Dispose()
    {
        _claude.Dispose();
        _cts.Dispose();
    }

    [Fact]
    public async Task A_goal_starts_in_the_folder_with_the_mode_of_the_config_and_a_stop_ends_it()
    {
        var manager = Manager();

        await manager.StartAsync(Request(_a1, goal: "The build is green."), Ct);

        Assert.Equal(new SessionReport("running", "https://claude.ai/code/session_test"), State(manager, _a1));
        var arguments = _claude.Arguments(_a1);
        Assert.Equal(["--remote-control=fix it", "--name=fix it", "--permission-mode", "auto", "--disallowedTools"], arguments[..5]);
        Assert.Equal(["AskUserQuestion", "mcp__*__check_session", "mcp__*__spawn_session", "mcp__*__stop_session", "mcp__*__list_sessions", "mcp__*__list_machines", "--append-system-prompt"], arguments[5..12]);
        Assert.Contains($"Your channel is session-{_a1}.", arguments[12], StringComparison.Ordinal);
        Assert.Equal("--", arguments[13]);
        Assert.StartsWith("/goal The task below", arguments[14], StringComparison.Ordinal);
        Assert.Contains("was refused permission to post it", arguments[14], StringComparison.Ordinal);
        Assert.EndsWith("The build is green.", arguments[14], StringComparison.Ordinal);
        Assert.Equal(15, arguments.Length);
        Assert.Equal(_claude.Worktree(_a1), _claude.StartedIn(_a1));
        Assert.Equal(_a1 + "\n", _claude.Tmux("list-sessions", "-F", "#{session_name}"));

        await manager.StopAsync(_a1, Ct);

        Assert.Equal("stopped", State(manager, _a1).Status);
        Assert.Empty(StandIn.Processes(_a1));
        Assert.Equal("", _claude.Tmux("list-sessions", "-F", "#{session_name}"));
    }

    [Theory]
    [InlineData("--version")]
    [InlineData("-p x")]
    [InlineData("/clear")]
    [InlineData("  /clear\n/exit")]
    [InlineData("clear")]
    [InlineData("it's \"quoted\" `id` $(touch pwned) ${HOME} \\ | & > pwned")]
    [InlineData("ends with a semicolon;")]
    [InlineData(";")]
    [InlineData("#{pane_pid} #(touch pwned) %1 ~ *")]
    [InlineData("first\n\nsecond\r\n\t! touch pwned\n")]
    [InlineData("ünïcödé 🚀")]
    public async Task Text_of_a_hub_arrives_as_it_is_behind_fixed_text(string text)
    {
        var manager = Manager();

        await manager.StartAsync(Request(_a1, goal: text), Ct);
        await manager.StartAsync(Request(_a2, prompt: text) with { Name = text.Contains('\r', StringComparison.Ordinal) ? "x" : text }, Ct);

        Assert.Null(State(manager, _a1).Error);
        Assert.Null(State(manager, _a2).Error);
        var goal = _claude.Arguments(_a1);
        Assert.Equal(15, goal.Length);
        Assert.StartsWith("/goal The task below has ended", goal[14], StringComparison.Ordinal);
        Assert.EndsWith("\n\n" + text, goal[14], StringComparison.Ordinal);
        var prompt = _claude.Arguments(_a2);
        Assert.Equal(15, prompt.Length);
        Assert.Equal("The task from the hub:\n\n" + text, prompt[14]);
        Assert.StartsWith("--remote-control=", prompt[0], StringComparison.Ordinal);
        Assert.StartsWith("--name=", prompt[1], StringComparison.Ordinal);
        Assert.Equal("", StandIn.Git(_claude.Folder, "status", "--porcelain"));
        Assert.Equal("", StandIn.Git(_claude.Worktree(_a1), "status", "--porcelain"));
        Assert.Empty(Directory.EnumerateFiles(_claude.Paths.State, "*.launch"));
    }

    [Fact]
    public async Task The_longest_goal_and_prompt_that_the_server_takes_arrive_whole()
    {
        var manager = Manager();
        var goal = new string('g', 3200);
        var prompt = new string('€', 20_000);

        await manager.StartAsync(Request(_a1, goal: goal) with { Channel = "session-0123456789abcdef" }, Ct);
        await manager.StartAsync(Request(_a2, prompt: prompt), Ct);

        Assert.EndsWith(goal, _claude.Arguments(_a1)[14], StringComparison.Ordinal);
        Assert.InRange(_claude.Arguments(_a1)[14].Length, 3200, 4000 + "/goal ".Length);
        Assert.EndsWith(prompt, _claude.Arguments(_a2)[14], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_request_outside_the_limits_of_the_config_starts_nothing()
    {
        var manager = Manager(maxSessions: 1);
        (SpawnRequest Request, string Reason)[] requests =
        [
            (Request("b1", goal: "x") with { Folder = "docs" }, "no folder 'docs'"),
            (Request("b2", goal: "x") with { Folder = _claude.Folder }, "no folder"),
            (Request("b3", goal: "x", prompt: "y"), "a goal or a prompt"),
            (Request("b4"), "a goal or a prompt"),
            (Request("b5", goal: new string('g', 4000)), "too long"),
            (Request("b6", prompt: "a\0b"), "control character"),
            (Request("b7", prompt: "a\u001bb"), "control character"),
            (Request("b8", prompt: "x") with { Name = "a\0b" }, "control character"),
        ];

        foreach (var (request, reason) in requests)
        {
            await manager.StartAsync(request, Ct);

            Assert.Equal("failed", State(manager, request.Id).Status);
            Assert.Contains(reason, State(manager, request.Id).Error, StringComparison.Ordinal);
            Assert.False(_claude.WasStarted(request.Id));
        }

        // The id becomes a file name and a name in tmux.
        await manager.StartAsync(Request("../b9", goal: "x"), Ct);
        await manager.StartAsync(Request("b9:1", goal: "x"), Ct);
        Assert.Equal(requests.Length, manager.Sessions.Count);

        // A failed session takes no place, and a running one does.
        await manager.StartAsync(Request(_c1, goal: "x"), Ct);
        await manager.StartAsync(Request(_c2, goal: "x"), Ct);
        Assert.Equal("running", State(manager, _c1).Status);
        Assert.Contains("at its maximum of 1", State(manager, _c2).Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_machine_that_is_not_ready_refuses_with_every_point_and_makes_nothing()
    {
        _claude.CommitToOrigin("new");
        foreach (var command in new[] { "auth status", "mcp list", "plugin list --json" })
        {
            _claude.Answer(command, "", 1);
        }

        // Every point at once, and each of them as long as it can be.
        _claude.Answer("mcp list --json", string.Join('\n', Enumerable.Range(0, 20).Select(static i => $$"""{"name":"{{i}}{{new string('m', 80)}}","state":"pending-approval"}""")));
        _claude.Trust();
        string[] tools = [.. Enumerable.Range(0, 10).Select(static i => i.ToString(CultureInfo.InvariantCulture) + new string('t', 59))];
        var folder = new string('f', 64);
        var settings = _claude.Settings() with
        {
            PermissionMode = "acceptEdits",
            Folders = new Dictionary<string, string>(StringComparer.Ordinal) { [folder] = _claude.Plain },
        };
        var manager = Manager(settings: settings);

        await manager.StartAsync(Request(_a1, goal: "x") with { Folder = folder, Tools = tools }, Ct);

        var error = State(manager, _a1).Error!;
        Assert.Equal("failed", State(manager, _a1).Status);
        var expected = (await _claude.Check(settings).RunAsync(folder, SessionFolder.Find(settings, folder), tools, Ct)).Where(static p => p.Advice is not null).ToArray();
        string[] names = ["folder_trust", "git_clone", "claude_sign_in", "permission_mode", "mcp_servers", "angelia", "plugins", .. tools.Select(static t => "tool:" + t)];
        Assert.Equal(names, expected.Select(static p => p.Name), StringComparer.Ordinal);
        Assert.EndsWith(string.Concat(expected.Select(static p => $"\n- {p.Name}: {p.Advice}")), error, StringComparison.Ordinal);

        // What the server takes.
        Assert.InRange(error.Length, 1001, 10_000);
        Assert.DoesNotContain(_claude.Plain, error, StringComparison.Ordinal);
        Assert.False(_claude.WasStarted(_a1));
        Assert.False(Directory.Exists(_claude.Paths.State));
    }

    [Fact]
    public async Task A_failed_check_fetches_nothing_into_the_clone()
    {
        var commit = _claude.CommitToOrigin("new");
        var before = _claude.StateOfClone();
        var manager = Manager();

        await manager.StartAsync(Request(_a1, goal: "x") with { Tools = ["missing"] }, Ct);

        Assert.Contains("\n- tool:missing: ", State(manager, _a1).Error, StringComparison.Ordinal);
        Assert.False(State(manager, _a1).WorktreeKept);
        Assert.Equal(before, _claude.StateOfClone());
        Assert.Throws<InvalidOperationException>(() => StandIn.Git(_claude.Folder, "cat-file", "-e", commit));
        Assert.False(Directory.Exists(_claude.Paths.State));
    }

    [Fact]
    public async Task A_folder_of_the_config_that_is_gone_is_one_of_the_points()
    {
        var settings = _claude.Settings() with { PermissionMode = "plan" };
        Directory.Delete(_claude.Folder, recursive: true);
        var manager = Manager(settings: settings);

        await manager.StartAsync(Request(_a1, goal: "x"), Ct);

        Assert.Contains("\n- folder: The folder 'app' does not exist any more. Choose", State(manager, _a1).Error, StringComparison.Ordinal);
        Assert.Contains("\n- permission_mode: ", State(manager, _a1).Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_worktree_comes_from_the_clone_that_was_checked()
    {
        // The config names a link, which leads to another clone once the check has begun. That one is not trusted.
        var root = Path.GetDirectoryName(_claude.Claude)!;
        StandIn.Git(root, "clone", "--quiet", _claude.Origin, "elsewhere");
        var link = Path.Combine(root, "link");
        Directory.CreateSymbolicLink(link, _claude.Folder);
        _claude.AnswerWith("auth status", "ln -sfn \"$root/elsewhere\" \"$root/link\"; echo '{\"loggedIn\":true,\"authMethod\":\"claude.ai\"}'");
        var settings = _claude.Settings() with { Folders = new Dictionary<string, string>(StringComparer.Ordinal) { ["app"] = link } };
        var manager = Manager(settings: settings);

        await manager.StartAsync(Request(_a1, goal: "x"), Ct);

        Assert.Equal(Path.Combine(root, "elsewhere"), Native.RealPath(link));
        Assert.Equal(Path.Combine(_claude.Folder, ".git"), StandIn.Git(_claude.StartedIn(_a1), "rev-parse", "--git-common-dir"));
    }

    [Fact]
    public async Task A_stop_during_the_check_wins_and_nothing_starts_after_it()
    {
        _claude.AnswerWith("auth status", "touch \"$root/checking\"; exec sleep 600");
        var manager = Manager();
        var start = manager.StartAsync(Request(_a1, goal: "x"), Ct);
        while (!File.Exists(Path.Combine(Path.GetDirectoryName(_claude.Claude)!, "checking")))
        {
            await Task.Delay(20, Ct);
        }

        await manager.StopAsync(_a1, Ct);
        await start;

        Assert.Equal(new SessionReport("stopped"), State(manager, _a1));
        Assert.False(_claude.WasStarted(_a1));
        Assert.False(Directory.Exists(_claude.Paths.Worktrees));
    }

    [Fact]
    public async Task A_folder_that_is_not_trusted_is_refused_by_its_key()
    {
        _claude.Trust();
        var manager = Manager();

        await manager.StartAsync(Request(_a1, goal: "x"), Ct);

        Assert.Contains("trust of the folder 'app' is not accepted", State(manager, _a1).Error, StringComparison.Ordinal);
        Assert.DoesNotContain(_claude.Folder, State(manager, _a1).Error, StringComparison.Ordinal);
        Assert.False(_claude.WasStarted(_a1));
    }

    [Fact]
    public async Task A_session_that_hangs_in_a_dialog_or_ends_at_once_fails_and_leaves_nothing_behind()
    {
        _claude.Behave("exec sleep 600");
        var manager = Manager(StandIn.Timings with { Start = TimeSpan.FromSeconds(1) });
        await manager.StartAsync(Request(_a1, goal: "x"), Ct);

        _claude.Behave("exit 1");
        await manager.StartAsync(Request(_a2, goal: "x"), Ct);

        // It answers the check, and is broken from then on.
        _claude.Behave(StandIn.Ready);
        _claude.Hook("post-checkout", "echo '#!/does/not/exist' > \"$root/claude\"");
        await manager.StartAsync(Request(_a3, goal: "x"), Ct);

        Assert.Contains("start dialogs", State(manager, _a1).Error, StringComparison.Ordinal);
        Assert.Equal("The claude command cannot be started: No such file or directory", State(manager, _a3).Error);
        Assert.Contains("ended while it started", State(manager, _a2).Error, StringComparison.Ordinal);
        Assert.Empty(StandIn.Processes(_a1));
        Assert.Equal("", _claude.Tmux("list-sessions", "-F", "#{session_name}"));
    }

    [Fact]
    public async Task A_stop_also_ends_detached_processes_and_those_that_ignore_it_and_nothing_else()
    {
        _claude.Behave("setsid nohup sleep 601 > /dev/null 2>&1 &\n(trap '' TERM; while :; do sleep 1; done) &\n" + StandIn.Ready);
        var manager = Manager();
        await manager.StartAsync(Request(_a1, goal: "x"), Ct);
        await manager.StartAsync(Request(_a2, goal: "x"), Ct);
        Assert.True(StandIn.Processes(_a1).Count >= 3);

        await manager.StopAsync(_a1, Ct);

        Assert.Equal("stopped", State(manager, _a1).Status);
        Assert.Empty(StandIn.Processes(_a1));
        Assert.True(StandIn.Processes(_a2).Count >= 3);
        Assert.Equal("running", State(manager, _a2).Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("trap '' HUP TERM\n")]
    public async Task A_session_ends_with_its_window(string trap)
    {
        _claude.Behave(trap + "sleep 300 &\n" + StandIn.Ready);
        await Manager().StartAsync(Request(_a1, goal: "x"), Ct);
        Assert.NotEmpty(StandIn.Processes(_a1));

        _claude.Tmux("kill-server");

        var until = DateTime.UtcNow.AddSeconds(20);
        while (StandIn.Processes(_a1).Count > 0 && DateTime.UtcNow < until)
        {
            await Task.Delay(50, Ct);
        }

        Assert.Empty(StandIn.Processes(_a1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_process_that_cleared_its_environment_ends_with_the_session(bool stop)
    {
        // A number of its own as the marker: this process carries no other.
        var seconds = Random.Shared.Next(100_000, 900_000).ToString(CultureInfo.InvariantCulture);
        _claude.Behave($"env -i setsid /bin/sleep {seconds} &\n(env -i setsid /bin/sh -c 'trap \"\" TERM; /bin/sleep {seconds}; /bin/sleep {seconds}' &)\n" + (stop ? StandIn.Ready : "sleep 1"));
        var manager = Manager();
        var start = manager.StartAsync(Request(_a1, goal: "x"), Ct);
        while (StandIn.WithArgument(seconds).Count < 3)
        {
            await Task.Delay(20, Ct);
        }

        await start;
        if (stop)
        {
            await manager.StopAsync(_a1, Ct);
        }

        Assert.Equal(stop ? "stopped" : "failed", State(manager, _a1).Status);
        Assert.Empty(StandIn.WithArgument(seconds));
        Assert.Empty(StandIn.Processes(_a1));
    }

    [Fact]
    public async Task A_tmux_server_without_sessions_has_none()
    {
        // For a moment it is like this after its last session has ended.
        _claude.Paths.CreateState();
        _claude.Tmux("start-server", ";", "set-option", "-g", "exit-empty", "off");
        var manager = Manager();

        Assert.Empty(await manager.TakeOverAsync(Ct));
        await manager.StopAsync(_a1, Ct);

        Assert.Equal("stopped", State(manager, _a1).Status);
    }

    [Fact]
    public async Task A_tmux_server_that_ends_while_it_is_asked_is_asked_again()
    {
        _claude.Paths.CreateState();
        using var server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        server.Bind(new UnixDomainSocketEndPoint(_claude.Paths.TmuxSocket));
        server.Listen();
        var taken = Manager().TakeOverAsync(Ct);

        using (await server.AcceptAsync(Ct))
        {
            File.Delete(_claude.Paths.TmuxSocket);
        }

        Assert.Empty(await taken);
    }

    [Fact]
    public async Task A_stop_of_a_session_that_the_agent_did_not_start_ends_nothing()
    {
        // The same command, by hand, under the name that the stop asks for, on the user's own terms.
        using var other = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/bin/bash", ["-c", "exec -a other sleep 600"]) { UseShellExecute = false })!;
        try
        {
            var manager = Manager();

            await manager.StopAsync("other", Ct);

            Assert.Equal("stopped", State(manager, "other").Status);
            Assert.False(other.HasExited);
        }
        finally
        {
            other.Kill();
        }
    }

    [Fact]
    public async Task A_stop_during_the_start_wins()
    {
        _claude.Behave("exec sleep 600");
        var manager = Manager();
        var start = manager.StartAsync(Request(_a1, goal: "x"), Ct);
        while (!_claude.WasStarted(_a1))
        {
            await Task.Delay(20, Ct);
        }

        await manager.StopAsync(_a1, Ct);
        await start;

        Assert.Equal("stopped", State(manager, _a1).Status);
        Assert.Empty(StandIn.Processes(_a1));
    }

    [Fact]
    public async Task A_time_out_does_not_ask_for_a_stop_that_is_going_on()
    {
        _claude.Behave("trap '' TERM\n" + StandIn.Ready);
        var manager = Manager();
        await manager.StartAsync(Request(_a1, goal: "x"), Ct);
        RunningSession[] running = [new(_a1, (long)TimeSpan.FromHours(24).TotalSeconds)];
        Assert.Equal(_a1, Assert.Single(manager.ToStop(running)));

        var stop = manager.StopAsync(_a1, Ct);

        Assert.False(stop.IsCompleted);
        Assert.Empty(manager.ToStop(running));
        await stop;
        Assert.Equal("stopped", State(manager, _a1).Status);
    }

    [Fact]
    public async Task A_stop_while_the_start_is_being_written_down_wins()
    {
        // Reading the session file holds the start up, until something is written in it.
        _claude.Behave("""mkfifo "$files/sessions/$$.json"; exec sleep 600""");
        var manager = Manager();
        var start = Task.Run(() => manager.StartAsync(Request(_a1, goal: "x"), Ct), Ct);
        var sessions = Path.Combine(_claude.Paths.ClaudeFolder, "sessions");
        while (!Directory.EnumerateFiles(sessions).Any())
        {
            await Task.Delay(20, Ct);
        }

        await Task.Delay(500, Ct);
        var stop = manager.StopAsync(_a1, Ct);
        await Task.WhenAny(stop, Task.Delay(1000, Ct));
        await using (var file = new FileStream(Directory.EnumerateFiles(sessions).Single(), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite, bufferSize: 0))
        {
            await file.WriteAsync("{}"u8.ToArray(), Ct);
        }

        await start;
        await stop;

        Assert.Equal("stopped", State(manager, _a1).Status);
        Assert.Empty(StandIn.Processes(_a1));
    }

    [Fact]
    public async Task A_stop_after_a_restart_does_not_signal_the_launcher()
    {
        _claude.Behave("trap '' TERM\n" + StandIn.Ready);
        await Manager().StartAsync(Request(_a1, goal: "x"), Ct);
        var restarted = Manager();
        var clock = System.Diagnostics.Stopwatch.StartNew();

        await restarted.StopAsync(_a1, Ct);

        // A launcher that is asked to end kills a claude that ignores that after 5 seconds, and the agent after 10.
        Assert.InRange(clock.Elapsed, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(19));
        Assert.Equal("stopped", State(restarted, _a1).Status);
        Assert.Empty(StandIn.Processes(_a1));
    }

    [Fact]
    public async Task A_session_gets_the_Claude_folder_of_this_run_of_the_agent_and_not_that_of_the_tmux_server()
    {
        await Manager(claudeConfigDir: "/first").StartAsync(Request(_a1, goal: "x"), Ct);
        _claude.Tmux("set-environment", "-g", "CLAUDE_CONFIG_DIR", "/old");
        await Manager(claudeConfigDir: "/second").StartAsync(Request(_a2, goal: "x"), Ct);
        await Manager().StartAsync(Request(_a3, goal: "x"), Ct);

        string[] Configured(string id) => [.. _claude.EnvironmentOf(id).Where(static v => v.StartsWith("CLAUDE_CONFIG_DIR=", StringComparison.Ordinal))];
        Assert.Equal(["CLAUDE_CONFIG_DIR=/first"], Configured(_a1));
        Assert.Equal(["CLAUDE_CONFIG_DIR=/second"], Configured(_a2));
        Assert.Empty(Configured(_a3));
    }

    [Theory]
    [InlineData("goal")]
    [InlineData("prompt")]
    public async Task A_session_knows_that_nobody_answers_and_cannot_ask(string kind)
    {
        var request = kind is "goal" ? Request(_a1, goal: "x") : Request(_a1, prompt: "x");

        await Manager().StartAsync(request, Ct);

        var arguments = _claude.Arguments(_a1);
        Assert.Equal(["--disallowedTools", "AskUserQuestion"], arguments[4..6]);
        Assert.Contains("SUPERPOWERS_UNATTENDED=1", _claude.EnvironmentOf(_a1), StringComparer.Ordinal);
        Assert.Contains("Do not stop to wait for an answer, because nobody will give one.", arguments[12], StringComparison.Ordinal);
        Assert.Contains("or \"Result: blocked\" when it needs something that you cannot get, and then say what that is.", arguments[12], StringComparison.Ordinal);
        Assert.All(arguments, static a => Assert.DoesNotContain("Waiting", a, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_session_is_unattended_whatever_the_tmux_server_hands_on()
    {
        // The server of an older agent, which did not set it, and then one that hands on another value. The tests can run in
        // a session that has it.
        _claude.Paths.CreateState();
        _claude.Tmux("new-session", "-d", "-s", "older", "sleep 60");
        _claude.Tmux("set-environment", "-g", "-u", "SUPERPOWERS_UNATTENDED");
        Assert.DoesNotContain("SUPERPOWERS_UNATTENDED", _claude.Tmux("show-environment", "-g"), StringComparison.Ordinal);
        await Manager().StartAsync(Request(_a1, goal: "x"), Ct);
        _claude.Tmux("set-environment", "-g", "SUPERPOWERS_UNATTENDED", "0");
        await Manager().StartAsync(Request(_a2, prompt: "x"), Ct);
        _claude.Tmux("kill-session", "-t", "older");

        string[] Unattended(string id) => [.. _claude.EnvironmentOf(id).Where(static v => v.StartsWith("SUPERPOWERS_UNATTENDED=", StringComparison.Ordinal))];
        Assert.Equal(["SUPERPOWERS_UNATTENDED=1"], Unattended(_a1));
        Assert.Equal(["SUPERPOWERS_UNATTENDED=1"], Unattended(_a2));
    }

    [Fact]
    public async Task A_session_gets_neither_the_worker_key_nor_the_tmux_of_the_agent()
    {
        Environment.SetEnvironmentVariable(AgentConfigFile.KeyVariable, "key-that-must-not-be-shown");
        try
        {
            var manager = Manager();
            await manager.StartAsync(Request(_a1, goal: "x"), Ct);

            Assert.DoesNotContain(_claude.EnvironmentOf(_a1), v => v.Contains("key-that-must-not-be-shown", StringComparison.Ordinal));
            Assert.Contains("PWD=" + _claude.Worktree(_a1), _claude.EnvironmentOf(_a1), StringComparer.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(AgentConfigFile.KeyVariable, null);
        }
    }

    private static SpawnRequest Request(string id, string? goal = null, string? prompt = null) => new(id, "app", "fix it", goal, prompt, "session-" + id);

    private static SessionReport State(SessionManager manager, string id) =>
        Assert.Single(manager.Sessions, s => string.Equals(s.Id, id, StringComparison.Ordinal)).State;

    private SessionManager Manager(SessionTimings? timings = null, int maxSessions = 5, string? claudeConfigDir = null, AgentSettings? settings = null) => new(
        settings ?? _claude.Settings(maxSessions: maxSessions),
        _claude.Paths with { ClaudeConfigDir = claudeConfigDir },
        timings ?? StandIn.Timings,
        new Tmux(_claude.Paths),
        _claude.Check(settings ?? _claude.Settings(), timings),
        new Worktrees(_claude.Paths, timings ?? StandIn.Timings, NullLogger<Worktrees>.Instance),
        NullLogger<SessionManager>.Instance);
}
