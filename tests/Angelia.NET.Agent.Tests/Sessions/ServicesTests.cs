using System.Net;
using Angelia.NET.Agent.Configuration;
using Angelia.NET.Agent.Server;
using Angelia.NET.Agent.Sessions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Angelia.NET.Agent.Tests.Sessions;

/// <summary>Fetching requests and reporting what became of them.</summary>
public sealed class ServicesTests : IDisposable
{
    private readonly string _a1 = StandIn.NewId();
    private readonly string _a2 = StandIn.NewId();
    private readonly StandIn _claude = new();
    private readonly FakeApi _api = new();
    private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(60));

    public void Dispose()
    {
        _claude.Dispose();
        _cts.Dispose();
    }

    [Fact]
    public async Task Requests_are_handled_after_a_failed_fetch_and_a_report_is_sent_until_it_arrives()
    {
        _api.Requests.Enqueue(null);
        _api.Requests.Enqueue(new FetchResponse([new SpawnRequest(_a1, "app", "x", "g", null, "session-" + _a1), new SpawnRequest(_a2, "nope", "x", "g", null, "session-" + _a2)], []));
        _api.Answers.Enqueue(HttpStatusCode.BadGateway);
        _api.Answers.Enqueue(HttpStatusCode.BadGateway);

        await RunAsync(async manager =>
        {
            // Two that failed, on either session, and then one that arrived for each.
            await UntilAsync(() => _api.Reports.Count >= 4);
            Assert.Contains(_api.Reports, r => string.Equals(r.Id, _a2, StringComparison.Ordinal) && string.Equals(r.Report.Status, "failed", StringComparison.Ordinal));
            Assert.Contains(_api.Reports, r => string.Equals(r.Id, _a1, StringComparison.Ordinal) && string.Equals(r.Report.Status, "running", StringComparison.Ordinal));

            _api.Requests.Enqueue(new FetchResponse([], [_a1]));
            await UntilAsync(() => manager.Sessions.Count == 0);
        });

        var last = _api.Reports.Last();
        Assert.Equal(_a1, last.Id);
        Assert.Equal("stopped", last.Report.Status);
        Assert.Equal(5, _api.Reports.Count);
    }

    [Fact]
    public async Task A_check_is_answered_until_the_answer_arrives_or_nobody_waits_for_it()
    {
        _api.Answers.Enqueue(HttpStatusCode.BadGateway);
        _api.Requests.Enqueue(new FetchResponse([], [], [new CheckRequest("first", "app", [])]));

        await RunAsync(async manager =>
        {
            await UntilAsync(() => _api.Checks.Count == 2);
            _api.Answers.Enqueue(HttpStatusCode.NotFound);
            _api.Requests.Enqueue(new FetchResponse([], [], [new CheckRequest("second", "nope", ["x"])]));
            await UntilAsync(() => _api.Checks.Count == 3);
            await Task.Delay(500, _cts.Token);
            Assert.Empty(manager.Sessions);
        });

        Assert.Equal("first first second", string.Join(' ', _api.Checks.Select(c => c.Id)));
        Assert.Equal("folder failed", string.Join(' ', _api.Checks.Last().Report.Points.Where(p => p.Advice is not null && !p.Name.Equals("permission_mode", StringComparison.Ordinal)).Select(p => $"{p.Name} {p.Outcome}")));
        Assert.Equal("tool:x", _api.Checks.Last().Report.Points[^1].Name);
        Assert.Empty(_api.Reports);
    }

    [Fact]
    public async Task A_session_that_the_server_does_not_know_is_reported_once()
    {
        _api.Answers.Enqueue(HttpStatusCode.NotFound);
        _api.Requests.Enqueue(new FetchResponse([], ["gone"]));

        await RunAsync(async manager =>
        {
            await UntilAsync(() => !_api.Reports.IsEmpty && manager.Sessions.Count == 0);
            await Task.Delay(300, _cts.Token);
        });

        Assert.Equal(("gone", new SessionReport("stopped")), Assert.Single(_api.Reports));
    }

    [Fact]
    public async Task A_session_that_is_still_starting_is_reported_again_until_it_runs()
    {
        _claude.Hook("post-checkout", StandIn.UntilReleased);
        _api.Requests.Enqueue(Spawn(_a1));

        await RunAsync(timings: StandIn.Timings with { Again = TimeSpan.FromMilliseconds(200) }, test: async _ =>
        {
            await UntilAsync(() => _api.Reports.Count >= 3);
            Assert.All(_api.Reports, r => Assert.Equal((_a1, new SessionReport("starting")), r));
            _claude.Release();
            await UntilReportedAsync(_a1, "running");
            var count = _api.Reports.Count;

            // Nothing more about the one that runs, and only its end about one that the agent did not start.
            _api.Requests.Enqueue(new FetchResponse([], [_a2]));
            await UntilReportedAsync(_a2, "stopped");
            await Task.Delay(500, _cts.Token);
            Assert.Equal(count + 1, _api.Reports.Count);
        });
    }

    [Fact]
    public async Task A_session_that_is_stopped_while_it_starts_is_reported_until_its_stop_had_its_turn()
    {
        _claude.Behave("exec sleep 600");
        _api.Requests.Enqueue(Spawn(_a1));

        await RunAsync(timings: StandIn.Timings with { Again = TimeSpan.FromMilliseconds(200), Start = TimeSpan.FromSeconds(30) }, test: async manager =>
        {
            await UntilAsync(() => _claude.WasStarted(_a1));

            // Another start has the turn, so the stop has to wait with the worktree.
            _claude.Hook("post-checkout", "touch \"$root/hook-runs\"\n" + StandIn.UntilReleased);
            _api.Requests.Enqueue(Spawn(_a2));
            await UntilAsync(() => File.Exists(Path.Combine(Path.GetDirectoryName(_claude.Claude)!, "hook-runs")));
            _api.Requests.Enqueue(new FetchResponse([], [_a1]));
            await UntilAsync(() => manager.Sessions.Any(s => string.Equals(s.Id, _a1, StringComparison.Ordinal) && s.Stopping));
            int Starting() => _api.Reports.Count(r => string.Equals(r.Id, _a1, StringComparison.Ordinal) && string.Equals(r.Report.Status, "starting", StringComparison.Ordinal));
            var count = Starting();
            await UntilAsync(() => Starting() >= count + 3);

            _claude.Release();
            await UntilReportedAsync(_a1, "stopped");
        });
    }

    [Fact]
    public async Task A_session_whose_process_ends_is_reported_as_stopped_without_a_request_and_leaves_nothing_behind()
    {
        _claude.Behave("setsid nohup sleep 601 > /dev/null 2>&1 &\n" + StandIn.Ready.Replace("exec sleep 600", StandIn.UntilReleased, StringComparison.Ordinal));
        _api.Requests.Enqueue(Spawn(_a1));

        await RunAsync(async manager =>
        {
            await UntilReportedAsync(_a1, "running");
            _claude.Release();
            await UntilAsync(() => manager.Sessions.Count == 0);
        });

        Assert.Equal("stopped", _api.Reports.Last().Report.Status);
        Assert.False(Directory.Exists(_claude.Worktree(_a1)));
        Assert.Empty(StandIn.Processes(_a1));
    }

    [Fact]
    public async Task Sessions_outlive_the_agent_and_a_new_run_reports_what_runs_and_what_is_gone()
    {
        _api.Requests.Enqueue(Spawn(_a1));
        _api.Requests.Enqueue(Spawn(_a2));
        await RunAsync(async _ =>
        {
            await UntilReportedAsync(_a1, "running");
            await UntilReportedAsync(_a2, "running");
        });
        var processes = StandIn.Processes(_a1);
        Assert.Equal(2, processes.Count);
        foreach (var pid in StandIn.Processes(_a2))
        {
            _ = Native.Kill(pid, Native.SigKill);
        }

        _api.Reports.Clear();
        _api.Running = [new RunningSession(_a1, null), new RunningSession(_a2, null)];

        // This run has another folder of Claude Code, which a session that was there already does not use.
        var paths = _claude.Paths with { ClaudeFolder = "/nowhere" };
        await RunAsync(paths: paths, test: async manager =>
        {
            await UntilReportedAsync(_a1, "running");
            await UntilReportedAsync(_a2, "stopped");
            Assert.Equal(processes, StandIn.Processes(_a1));
            Assert.Contains(manager.Sessions, s => string.Equals(s.Id, _a1, StringComparison.Ordinal));

            // It can still be stopped.
            _api.Requests.Enqueue(new FetchResponse([], [_a1]));
            await UntilReportedAsync(_a1, "stopped");
        });

        Assert.Equal("https://claude.ai/code/session_test", _api.Reports.First(r => string.Equals(r.Id, _a1, StringComparison.Ordinal)).Report.Link);
        Assert.Empty(StandIn.Processes(_a1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_run_handles_the_worktrees_of_sessions_that_are_gone_and_leaves_those_that_run(bool changed)
    {
        _api.Requests.Enqueue(Spawn(_a1));
        _api.Requests.Enqueue(Spawn(_a2));
        await RunAsync(async _ =>
        {
            await UntilReportedAsync(_a1, "running");
            await UntilReportedAsync(_a2, "running");
        });
        if (changed)
        {
            await File.WriteAllTextAsync(Path.Combine(_claude.Worktree(_a2), "new"), "", _cts.Token);
        }

        foreach (var pid in StandIn.Processes(_a2))
        {
            _ = Native.Kill(pid, Native.SigKill);
        }

        // The server does not say that it takes the session for running, so the agent has to see this by itself.
        _api.Reports.Clear();
        await RunAsync(async manager =>
        {
            await UntilAsync(() => manager.Sessions.All(s => !string.Equals(s.Id, _a2, StringComparison.Ordinal)));
        });

        Assert.Equal(changed, Assert.Single(_api.Reports, r => string.Equals(r.Id, _a2, StringComparison.Ordinal)).Report.WorktreeKept);
        Assert.Equal(changed, Directory.Exists(_claude.Worktree(_a2)));
        Assert.True(Directory.Exists(_claude.Worktree(_a1)));
        Assert.NotEmpty(StandIn.Processes(_a1));

        // Once the server knows, the next run has nothing to say about it.
        _api.Reports.Clear();
        await RunAsync(_ => UntilReportedAsync(_a1, "running"));
        Assert.DoesNotContain(_api.Reports, r => string.Equals(r.Id, _a2, StringComparison.Ordinal));
        Assert.Equal(changed, Directory.Exists(_claude.Worktree(_a2)));
    }

    [Fact]
    public async Task A_session_that_was_starting_when_the_agent_ended_is_followed_to_its_start()
    {
        _claude.Behave(StandIn.UntilReleased + StandIn.Ready);
        _api.Requests.Enqueue(Spawn(_a1));
        await RunAsync(_ => UntilAsync(() => _claude.WasStarted(_a1)));
        Assert.Empty(_api.Reports);

        _claude.Release();
        await RunAsync(_ => UntilReportedAsync(_a1, "running"));

        Assert.Equal("running", Assert.Single(_api.Reports).Report.Status);
    }

    [Fact]
    public async Task A_session_is_stopped_once_its_result_is_older_than_the_time_out()
    {
        _api.Requests.Enqueue(Spawn(_a1));
        _api.Requests.Enqueue(Spawn(_a2));

        await RunAsync(
            async manager =>
            {
                await UntilReportedAsync(_a1, "running");
                await UntilReportedAsync(_a2, "running");
                _api.Running = [new RunningSession(_a1, 60), new RunningSession(_a2, 59)];
                await UntilReportedAsync(_a1, "stopped");
                var heartbeats = _api.Heartbeats;
                await UntilAsync(() => _api.Heartbeats >= heartbeats + 2);
                var other = Assert.Single(manager.Sessions, s => string.Equals(s.Id, _a2, StringComparison.Ordinal));
                Assert.False(other.Stopping);
                Assert.Equal("running", other.State.Status);
            },
            resultTimeout: TimeSpan.FromSeconds(60));

        Assert.Empty(StandIn.Processes(_a1));
        Assert.False(Directory.Exists(_claude.Worktree(_a1)));
        Assert.NotEmpty(StandIn.Processes(_a2));
    }

    [Fact]
    public async Task A_link_that_comes_later_is_reported_and_a_session_without_one_runs_all_the_same()
    {
        _claude.Behave("""echo '{}' > "$files/sessions/$$.json"; until [ -e "$root/released" ]; do sleep 0.05; done; echo '{"bridgeSessionId":"session_late"}' > "$files/sessions/$$.json"; exec sleep 600""");
        _api.Requests.Enqueue(Spawn(_a1));

        await RunAsync(async _ =>
        {
            await UntilReportedAsync(_a1, "running");
            _claude.Release();
            await UntilAsync(() => _api.Reports.Count == 2);
        });

        Assert.Equal([new SessionReport("running"), new SessionReport("running", "https://claude.ai/code/session_late")], _api.Reports.Select(r => r.Report));
    }

    [Fact]
    public async Task A_report_that_the_server_refuses_does_not_hold_up_the_others()
    {
        _api.Answers.Enqueue(HttpStatusCode.BadRequest);
        _api.Requests.Enqueue(new FetchResponse([], ["gone1", "gone2"]));

        await RunAsync(manager => UntilAsync(() => _api.Reports.Count == 2 && manager.Sessions.Count == 0));
    }

    private async Task UntilAsync(Func<bool> condition)
    {
        while (!condition())
        {
            await Task.Delay(20, _cts.Token);
        }
    }

    /// <summary>One run of the agent, from its start to its end, with every service it has.</summary>
    private async Task RunAsync(Func<SessionManager, Task> test, TimeSpan? resultTimeout = null, AgentPaths? paths = null, SessionTimings? timings = null)
    {
        var settings = _claude.Settings() with { ResultTimeout = resultTimeout ?? TimeSpan.FromHours(24) };
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        AgentProgram.AddAgent(builder.Services, settings, paths ?? _claude.Paths, new HttpClientHandler());
        builder.Services.AddSingleton<IWorkerApi>(_api);
        builder.Services.AddSingleton(timings ?? StandIn.Timings);
        using var host = builder.Build();
        await host.StartAsync(_cts.Token);
        await test(host.Services.GetRequiredService<SessionManager>());
        await host.StopAsync(_cts.Token);
    }

    private static FetchResponse Spawn(string id) => new([new SpawnRequest(id, "app", "x", "g", null, "session-" + id)], []);

    private Task UntilReportedAsync(string id, string status) => UntilAsync(() =>
        _api.Reports.Any(r => string.Equals(r.Id, id, StringComparison.Ordinal) && string.Equals(r.Report.Status, status, StringComparison.Ordinal)));
}
