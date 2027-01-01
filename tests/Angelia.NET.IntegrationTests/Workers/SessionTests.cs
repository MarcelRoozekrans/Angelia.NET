using System.Net;
using System.Text.Json;
using Angelia.NET.Workers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using Npgsql;
using Xunit;

namespace Angelia.NET.IntegrationTests.Workers;

/// <summary><c>spawn_session</c>, <c>list_sessions</c> and <c>stop_session</c> against a double for the agent.</summary>
public sealed class SessionTests : IAsyncLifetime, IDisposable
{
    private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(60));
    private readonly SessionHost _host = new();
    private McpClient _hub = null!;
    private AgentDouble _agent = null!;

    private CancellationToken Ct => _cts.Token;

    public async Task InitializeAsync()
    {
        await _host.InitializeAsync();
        _hub = await _host.ConnectHubAsync("user-1", Ct);
        _agent = new AgentDouble(_host.CreateClient(), AngeliaFactory.Machine, _host.WorkerKey);
    }

    public async Task DisposeAsync()
    {
        await _agent.DisposeAsync();
        await _hub.DisposeAsync();
        await ((IAsyncLifetime)_host).DisposeAsync();
    }

    public void Dispose() => _cts.Dispose();

    [Fact]
    public async Task A_session_runs_posts_its_result_and_is_stopped()
    {
        await _agent.StartAsync(Ct);

        var spawned = await _hub.CallJsonAsync("spawn_session", Spawn(("name", "fix it"), ("goal", "--the build\nis 'green'; $(id)"), ("tools", Tools("github", "my 'mailbox'"))), Ct);

        var id = spawned.GetProperty("id").GetString()!;
        var channel = spawned.GetProperty("channel").GetString()!;
        Assert.Equal("running", spawned.GetProperty("status").GetString());
        Assert.Equal("session-" + id, channel);
        var order = Assert.Single(_agent.Spawns);
        Assert.Equal(id, order.GetProperty("id").GetString());
        Assert.Equal("app", order.GetProperty("folder").GetString());
        Assert.Equal("fix it", order.GetProperty("name").GetString());
        Assert.Equal("--the build\nis 'green'; $(id)", order.GetProperty("goal").GetString());
        Assert.Equal(JsonValueKind.Null, order.GetProperty("prompt").ValueKind);
        Assert.Equal(channel, order.GetProperty("channel").GetString());
        Assert.Equal(["github", "my 'mailbox'"], order.GetProperty("tools").EnumerateArray().Select(static t => t.GetString()), StringComparer.Ordinal);

        var session = Assert.Single(await SessionsAsync());
        Assert.Equal(id, session.GetProperty("id").GetString());
        Assert.Equal(AngeliaFactory.Machine, session.GetProperty("machine").GetString());
        Assert.Equal("app", session.GetProperty("folder").GetString());
        Assert.Equal("fix it", session.GetProperty("name").GetString());
        Assert.Equal("running", session.GetProperty("status").GetString());
        Assert.Equal(channel, session.GetProperty("channel").GetString());
        Assert.Equal(AgentDouble.Link, session.GetProperty("link").GetString());
        Assert.True(DateTimeOffset.UtcNow - session.GetProperty("started_at").GetDateTimeOffset() < TimeSpan.FromMinutes(1));
        Assert.False(session.GetProperty("result_posted").GetBoolean());

        await _hub.PostAsync(channel, "session", "Result: done\n\nThe build is green.", Ct);
        Assert.True(Assert.Single(await SessionsAsync()).GetProperty("result_posted").GetBoolean());

        var stopped = await _hub.CallJsonAsync("stop_session", Id(id), Ct);
        Assert.Equal("stopped", stopped.GetProperty("status").GetString());
        Assert.Equal([id], _agent.Stops);
        var after = Assert.Single(await SessionsAsync());
        Assert.Equal("stopped", after.GetProperty("status").GetString());
        Assert.Equal(AgentDouble.Link, after.GetProperty("link").GetString());

        // Stopping it again has nothing left to do and asks the agent nothing.
        Assert.Equal("stopped", (await _hub.CallJsonAsync("stop_session", Id(id), Ct)).GetProperty("status").GetString());
        Assert.Single(_agent.Stops);
    }

    [Theory]
    [InlineData("Result: done", true)]
    [InlineData("**Result:** blocked\nneeds a key", true)]
    [InlineData("## result: Failed", true)]
    [InlineData("Waiting: is the result: done?", false)]
    [InlineData("Result: donequestion", false)]
    [InlineData("The Result: done", false)]
    [InlineData("Result failed to upload", false)]
    [InlineData("__Result:__ done", true)]
    [InlineData("_Result: done_", true)]
    [InlineData("> **Result**: `DONE`", true)]
    [InlineData("# _Result_:\n\n__failed__", true)]
    [InlineData("Result: done.", true)]
    [InlineData("Result - done", false)]
    [InlineData("Result: not done", false)]
    [InlineData("Result: done_later", false)]
    [InlineData("Result: done2", false)]
    [InlineData("(Result: done)", false)]
    [InlineData("Hello\nResult: done", false)]
    public async Task Only_a_result_counts_as_one(string body, bool counts)
    {
        await _agent.StartAsync(Ct);
        var spawned = await _hub.CallJsonAsync("spawn_session", Spawn(("prompt", "x")), Ct);

        await _hub.PostAsync(spawned.GetProperty("channel").GetString()!, "session", body, Ct);

        Assert.Equal(counts, Assert.Single(await SessionsAsync()).GetProperty("result_posted").GetBoolean());
        var running = Assert.Single((await _agent.BeatAsync(Ct)).GetProperty("sessions").EnumerateArray());
        Assert.Equal(counts ? JsonValueKind.Number : JsonValueKind.Null, running.GetProperty("result_age_seconds").ValueKind);
    }

    [Fact]
    public async Task A_request_that_is_not_valid_starts_nothing()
    {
        await _agent.StartAsync(Ct);
        (Dictionary<string, object?> Arguments, string Reason)[] requests =
        [
            (Spawn(), "Give a 'goal' or a 'prompt'."),
            (Spawn(("goal", "a"), ("prompt", "b")), "not both"),
            (Spawn(("prompt", " /clear")), "must not start with '/'"),
            (Spawn(("goal", new string('g', SessionText.MaxGoal + 1))), "at most"),
            (Spawn(("goal", " ")), "must not be empty"),
            (Spawn(("goal", 1)), "must be a string"),
            (Spawn(("prompt", "x"), ("name", "--name")), "'name'"),
            (Spawn(("prompt", "x"), ("permission_mode", "bypassPermissions")), "'permission_mode' is not a field"),
            (Spawn(("prompt", "x"), ("Goal", null)), "'Goal' is not a field"),
            (Spawn(("prompt", "x"), ("tools", "github")), "'tools' must be a list of strings"),
            (Spawn(("prompt", "x"), ("tools", new object?[] { "github", 1 })), "'tools' must be a list of strings"),
            (Spawn(("prompt", "x"), ("tools", new object?[] { null })), "'tools' must be a list of strings"),
            (Spawn(("prompt", "x"), ("tools", Enumerable.Repeat("a", 11).ToArray())), "at most 10 names"),
            (Spawn(("prompt", "x"), ("tools", new[] { new string('t', 61) })), "1 to 60 characters"),
            (Spawn(("prompt", "x"), ("tools", Tools(" "))), "1 to 60 characters"),
            (Spawn(("prompt", "x"), ("tools", Tools("a\nb"))), "without control characters"),
            (Spawn(("prompt", "x"), ("machine", "machine-three")), "There is no machine 'machine-three'"),
            (Spawn(("prompt", "x"), ("machine", AngeliaFactory.OtherMachine)), "is offline"),
            (Spawn(("prompt", "x"), ("folder", "/etc")), "has no folder '/etc'. Its folders are: app, docs."),
        ];

        foreach (var (arguments, reason) in requests)
        {
            var result = await _hub.CallAsync("spawn_session", arguments, Ct);
            var check = await _hub.CallAsync("check_session", arguments, Ct);

            Assert.True(result.IsError, reason);
            Assert.Contains(reason, result.Text(), StringComparison.Ordinal);
            Assert.True(check.IsError, reason);
            Assert.StartsWith(result.Text(), check.Text(), StringComparison.Ordinal);
            Assert.Equal(reason is "is offline", check.Text().Contains("may also be older", StringComparison.Ordinal));
        }

        Assert.Empty(_agent.Checks);
        Assert.Empty(await SessionsAsync());
        Assert.Empty(_agent.Spawns);
        Assert.True((await _hub.CallAsync("list_sessions", new(StringComparer.Ordinal) { ["owner"] = "user-2" }, Ct)).IsError);
        Assert.True((await _hub.CallAsync("stop_session", new(StringComparer.Ordinal) { ["id"] = "x", ["force"] = true }, Ct)).IsError);
    }

    [Fact]
    public async Task A_machine_takes_no_more_than_its_maximum_also_at_the_same_time()
    {
        await _agent.StartAsync(Ct);

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => _hub.CallAsync("spawn_session", Spawn(("prompt", "x")), Ct)));

        Assert.Equal(2, results.Count(r => r.IsError != true));
        Assert.All(results.Where(r => r.IsError == true), r => Assert.Contains("at its maximum of 2 sessions", r.Text(), StringComparison.Ordinal));
        Assert.Equal(2, _agent.Spawns.Count);

        // A session that ended, stopped or failed, makes room.
        var sessions = await SessionsAsync();
        await _hub.CallJsonAsync("stop_session", Id(sessions[0].GetProperty("id").GetString()!), Ct);
        Assert.Equal(HttpStatusCode.NoContent, await _agent.ReportAsync(sessions[1].GetProperty("id").GetString()!, """{"status":"failed","error":"it broke"}""", Ct));
        await _hub.CallJsonAsync("spawn_session", Spawn(("prompt", "x")), Ct);
        await _hub.CallJsonAsync("spawn_session", Spawn(("prompt", "x")), Ct);
        Assert.Contains(await SessionsAsync(), s => string.Equals(s.GetProperty("error").GetString(), "it broke", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_check_returns_every_point_and_starts_nothing()
    {
        await _agent.StartAsync(Ct);
        string[] tools = [.. Enumerable.Range(0, 10).Select(i => new string((char)('a' + i), 60))];
        _agent.OnCheck = _ => """{"points":[{"name":"folder","outcome":"ok"},{"name":"git_remote","outcome":"not_checked"}]}""";

        // More than the machine takes as sessions, because a check takes no place.
        foreach (var _ in Enumerable.Range(0, 3))
        {
            var ready = await _hub.CallJsonAsync("check_session", Spawn(("goal", "x"), ("name", "a"), ("tools", tools)), Ct);
            Assert.True(ready.GetProperty("ready").GetBoolean());
            Assert.Equal(2, ready.GetProperty("points").GetArrayLength());
        }

        _agent.OnCheck = _ => """{"points":[{"name":"folder","outcome":"ok"},{"name":"tool:github","outcome":"failed","advice":"Sign in."}]}""";
        var failed = await _hub.CallJsonAsync("check_session", Spawn(("prompt", "x")), Ct);

        Assert.False(failed.GetProperty("ready").GetBoolean());
        Assert.Equal(
            """[{"name":"folder","outcome":"ok","advice":null},{"name":"tool:github","outcome":"failed","advice":"Sign in."}]""",
            failed.GetProperty("points").GetRawText());
        Assert.Equal(4, _agent.Checks.Count);
        Assert.Equal("app", _agent.Checks[0].GetProperty("folder").GetString());
        Assert.Equal(string.Join(' ', tools), string.Join(' ', _agent.Checks[0].GetProperty("tools").EnumerateArray().Select(t => t.GetString())));
        Assert.Empty(_agent.Checks[3].GetProperty("tools").EnumerateArray());
        Assert.Empty(_agent.Spawns);
        Assert.Empty(await SessionsAsync());
        Assert.Equal(0, _host.Services.GetRequiredService<Checks>().Count);
    }

    [Fact]
    public async Task A_check_that_the_agent_does_not_answer_says_that_the_agent_may_be_older()
    {
        _agent.OnCheck = _ => null;
        await _agent.StartAsync(Ct);

        var result = await _hub.CallAsync("check_session", Spawn(("prompt", "x")), Ct);

        Assert.True(result.IsError);
        Assert.Contains("did not answer the check in time", result.Text(), StringComparison.Ordinal);
        Assert.Contains("may also be older than this server", result.Text(), StringComparison.Ordinal);
        Assert.Equal(0, _host.Services.GetRequiredService<Checks>().Count);

        // Its sessions still work.
        Assert.Equal("running", (await _hub.CallJsonAsync("spawn_session", Spawn(("prompt", "x"), ("tools", Tools("github"))), Ct)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_check_is_handed_out_once_and_only_its_machine_can_answer_it()
    {
        const string ok = """{"points":[{"name":"folder","outcome":"ok"}]}""";
        await _agent.BeatAsync(Ct);
        await using var other = new AgentDouble(_host.CreateClient(), AngeliaFactory.OtherMachine, _host.OtherWorkerKey);
        await other.BeatAsync(Ct);
        var call = _hub.CallJsonAsync("check_session", Spawn(("prompt", "x")), Ct);
        Assert.Empty((await other.FetchAsync(0, Ct)).GetProperty("check").EnumerateArray());
        var id = Assert.Single((await _agent.FetchAsync(10, Ct)).GetProperty("check").EnumerateArray()).GetProperty("id").GetString()!;

        Assert.Empty((await _agent.FetchAsync(0, Ct)).GetProperty("check").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, await other.AnswerCheckAsync(id, ok, Ct));
        Assert.Equal(HttpStatusCode.NotFound, await _agent.AnswerCheckAsync("none", ok, Ct));
        using var http = _host.CreateClient();
        using var forbidden = await http.PostWorkerAsync(AngeliaFactory.Machine, "checks/" + id, ok, _host.OtherWorkerKey, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        string[] invalid =
        [
            """{}""",
            """{"points":null}""",
            """{"points":[]}""",
            """{"points":[null]}""",
            """{"points":[{"name":"a"}]}""",
            """{"points":[{"name":"","outcome":"ok"}]}""",
            """{"points":[{"name":"a","outcome":"fine"}]}""",
            $$"""{"points":[{"name":"a","outcome":"failed","advice":"{{new string('a', 2001)}}"}]}""",
            $$"""{"points":[{{string.Join(',', Enumerable.Repeat("""{"name":"a","outcome":"ok"}""", 51))}}]}""",
        ];
        foreach (var json in invalid)
        {
            Assert.Equal(HttpStatusCode.BadRequest, await _agent.AnswerCheckAsync(id, json, Ct));
        }

        Assert.False(call.IsCompleted);
        Assert.Equal(HttpStatusCode.NoContent, await _agent.AnswerCheckAsync(id, ok, Ct));
        Assert.True((await call).GetProperty("ready").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, await _agent.AnswerCheckAsync(id, ok, Ct));
    }

    [Fact]
    public async Task A_refusal_of_the_agent_is_the_error_of_the_spawn()
    {
        _agent.OnSpawn = _ => """{"status":"failed","error":"The folder 'app' is not trusted."}""";
        await _agent.StartAsync(Ct);

        var result = await _hub.CallAsync("spawn_session", Spawn(("prompt", "x")), Ct);

        Assert.True(result.IsError);
        Assert.Contains("The folder 'app' is not trusted.", result.Text(), StringComparison.Ordinal);
        Assert.Equal("failed", Assert.Single(await SessionsAsync()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_worktree_that_stays_is_in_the_list_and_an_agent_that_does_not_know_worktrees_still_reports()
    {
        await _agent.StartAsync(Ct);
        var id = (await _hub.CallJsonAsync("spawn_session", Spawn(("prompt", "x")), Ct)).GetProperty("id").GetString()!;
        Assert.False(Assert.Single(await SessionsAsync()).GetProperty("worktree_kept").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, await _agent.ReportAsync(id, """{"status":"stopped","worktree_kept":true}""", Ct));
        Assert.True(Assert.Single(await SessionsAsync()).GetProperty("worktree_kept").GetBoolean());

        // The last report counts, and an older agent leaves the field out.
        Assert.Equal(HttpStatusCode.NoContent, await _agent.ReportAsync(id, """{"status":"stopped"}""", Ct));
        Assert.False(Assert.Single(await SessionsAsync()).GetProperty("worktree_kept").GetBoolean());
    }

    [Fact]
    public async Task A_request_that_nobody_fetches_is_taken_back()
    {
        await _agent.BeatAsync(Ct);

        var result = await _hub.CallAsync("spawn_session", Spawn(("prompt", "x")), Ct);

        Assert.True(result.IsError);
        Assert.Contains("did not pick up the request", result.Text(), StringComparison.Ordinal);
        Assert.Empty((await _agent.FetchAsync(0, Ct)).GetProperty("spawn").EnumerateArray());
        var session = Assert.Single(await SessionsAsync());
        Assert.Equal("failed", session.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, await _agent.ReportAsync(session.GetProperty("id").GetString()!, """{"status":"running"}""", Ct));
    }

    [Fact]
    public async Task A_session_that_is_not_reported_yet_is_starting_and_can_be_stopped()
    {
        _agent.OnSpawn = _ => null;
        await _agent.StartAsync(Ct);

        var spawned = await _hub.CallJsonAsync("spawn_session", Spawn(("prompt", "x")), Ct);

        Assert.Equal("starting", spawned.GetProperty("status").GetString());
        Assert.Equal("stopped", (await _hub.CallJsonAsync("stop_session", Id(spawned.GetProperty("id").GetString()!), Ct)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_stop_that_is_not_confirmed_is_asked_again()
    {
        _agent.OnStop = _ => null;
        await _agent.StartAsync(Ct);
        var id = (await _hub.CallJsonAsync("spawn_session", Spawn(("prompt", "x")), Ct)).GetProperty("id").GetString()!;

        Assert.Equal("running", (await _hub.CallJsonAsync("stop_session", Id(id), Ct)).GetProperty("status").GetString());
        Assert.Equal("running", (await _hub.CallJsonAsync("stop_session", Id(id), Ct)).GetProperty("status").GetString());

        Assert.Equal([id, id], _agent.Stops);
    }

    [Fact]
    public async Task A_session_that_the_server_gave_up_on_can_still_be_stopped()
    {
        await _agent.StartAsync(Ct);
        await ExecuteAsync("""
            INSERT INTO sessions (id, owner_sub, machine, folder, name, prompt, channel, status, started_at, spawn_fetched_at) VALUES
              ('silent', 'user-1', 'machine-one', 'app', 'a', 'x', 'session-silent', 'starting', now() - interval '400 seconds', now() - interval '301 seconds')
            """);
        Assert.Equal("failed", Assert.Single(await SessionsAsync()).GetProperty("status").GetString());

        Assert.Equal("stopped", (await _hub.CallJsonAsync("stop_session", Id("silent"), Ct)).GetProperty("status").GetString());

        Assert.Equal(["silent"], _agent.Stops);
    }

    [Fact]
    public async Task A_spawn_whose_caller_went_away_is_taken_back()
    {
        await _agent.BeatAsync(Ct);
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var spawn = _hub.CallAsync("spawn_session", Spawn(("prompt", "x")), gone.Token);
        while ((await SessionsAsync()).Count == 0)
        {
            await Task.Delay(20, Ct);
        }

        await gone.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => spawn);

        JsonElement session;
        do
        {
            await Task.Delay(20, Ct);
            session = Assert.Single(await SessionsAsync());
        }
        while (string.Equals(session.GetProperty("status").GetString(), "starting", StringComparison.Ordinal));

        Assert.Contains("The call ended", session.GetProperty("error").GetString(), StringComparison.Ordinal);
        Assert.Empty((await _agent.FetchAsync(0, Ct)).GetProperty("spawn").EnumerateArray());
    }

    [Fact]
    public async Task A_report_with_a_character_that_the_database_cannot_store_still_counts()
    {
        _agent.OnSpawn = _ => """{"status":"failed","error":"bad\u0000 output"}""";
        await _agent.StartAsync(Ct);

        Assert.Contains("bad output", (await _hub.CallAsync("spawn_session", Spawn(("prompt", "x")), Ct)).Text(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_subject_neither_sees_nor_stops_a_session()
    {
        await _agent.StartAsync(Ct);
        var id = (await _hub.CallJsonAsync("spawn_session", Spawn(("prompt", "x")), Ct)).GetProperty("id").GetString()!;
        await using var other = await _host.ConnectHubAsync("user-2", Ct);

        var stop = await other.CallAsync("stop_session", Id(id), Ct);
        var unknown = await other.CallAsync("stop_session", Id("0123456789abcdef"), Ct);

        Assert.True(stop.IsError);
        Assert.Equal(unknown.Text().Replace("0123456789abcdef", id, StringComparison.Ordinal), stop.Text());
        Assert.Empty((await other.CallJsonAsync("list_sessions", new(StringComparer.Ordinal), Ct)).GetProperty("sessions").EnumerateArray());
        Assert.Equal("running", Assert.Single(await SessionsAsync()).GetProperty("status").GetString());
        Assert.Empty(_agent.Stops);
    }

    [Fact]
    public async Task Another_machine_neither_fetches_nor_reports_a_session()
    {
        await _agent.BeatAsync(Ct);
        await using var other = new AgentDouble(_host.CreateClient(), AngeliaFactory.OtherMachine, _host.OtherWorkerKey);
        await other.BeatAsync(Ct);
        var spawn = _hub.CallJsonAsync("spawn_session", Spawn(("prompt", "x")), Ct);
        var id = Assert.Single((await _agent.FetchAsync(10, Ct)).GetProperty("spawn").EnumerateArray()).GetProperty("id").GetString()!;

        Assert.Empty((await other.FetchAsync(0, Ct)).GetProperty("spawn").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, await other.ReportAsync(id, """{"status":"stopped"}""", Ct));

        using var http = _host.CreateClient();
        using var forbidden = await http.PostWorkerAsync(AngeliaFactory.Machine, "sessions/" + id, """{"status":"stopped"}""", _host.OtherWorkerKey, Ct);
        using var forbiddenFetch = await http.PostWorkerAsync(AngeliaFactory.Machine, "requests", """{"timeout_seconds":0}""", _host.OtherWorkerKey, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenFetch.StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, await _agent.ReportAsync(id, """{"status":"running"}""", Ct));
        Assert.Equal("running", (await spawn).GetProperty("status").GetString());
        Assert.Single(await SessionsAsync(AngeliaFactory.Machine));
        Assert.Empty(await SessionsAsync(AngeliaFactory.OtherMachine));
    }

    [Theory]
    [InlineData("""{"status":"finished"}""")]
    [InlineData("""{"link":"https://claude.ai/code/session_x"}""")]
    [InlineData("""{"status":"running","link":"http://claude.ai/code/session_x"}""")]
    [InlineData("""{"status":"running","link":"https://claude.ai.example/code"}""")]
    [InlineData("""{"status":"running","link":"https://user@claude.ai/code"}""")]
    [InlineData("""{"status":"running","link":"javascript:alert(1)"}""")]
    [InlineData("""{"status":"running","link":"https://claude.ai/\u0000"}""")]
    public async Task An_invalid_report_is_refused(string json)
    {
        await _agent.StartAsync(Ct);
        var id = (await _hub.CallJsonAsync("spawn_session", Spawn(("prompt", "x")), Ct)).GetProperty("id").GetString()!;

        Assert.Equal(HttpStatusCode.BadRequest, await _agent.ReportAsync(id, json, Ct));
        Assert.Equal(AgentDouble.Link, Assert.Single(await SessionsAsync()).GetProperty("link").GetString());
    }

    [Fact]
    public async Task A_heartbeat_answers_with_the_running_sessions_of_the_machine_and_the_age_of_each_result()
    {
        await _agent.BeatAsync(Ct);
        await ExecuteAsync("""
            INSERT INTO sessions (id, owner_sub, machine, folder, name, prompt, channel, status, started_at, spawn_fetched_at) VALUES
              ('a-done', 'user-1', 'machine-one', 'app', 'a', 'x', 'session-a-done', 'running', now(), now()),
              ('b-busy', 'user-2', 'machine-one', 'app', 'b', 'x', 'session-b-busy', 'running', now(), now()),
              ('c-ended', 'user-1', 'machine-one', 'app', 'c', 'x', 'session-c-ended', 'stopped', now(), now()),
              ('d-new', 'user-1', 'machine-one', 'app', 'd', 'x', 'session-d-new', 'starting', now(), now()),
              ('e-other', 'user-1', 'machine-two', 'app', 'e', 'x', 'session-e-other', 'running', now(), now());
            INSERT INTO messages (channel, sender, body, posted_at) VALUES
              ('session-a-done', 's', 'Result: failed', now() - interval '3 hours'),
              ('session-a-done', 's', 'Result: done', now() - interval '2 hours'),
              ('session-a-done', 's', 'thanks', now()),
              ('session-b-busy', 's', 'Waiting: which one?', now())
            """);

        var sessions = (await _agent.BeatAsync(Ct)).GetProperty("sessions").EnumerateArray().ToArray();

        Assert.Equal("a-done,b-busy", string.Join(',', sessions.Select(s => s.GetProperty("id").GetString())));
        Assert.InRange(sessions[0].GetProperty("result_age_seconds").GetInt64(), 7200, 7260);
        Assert.Equal(JsonValueKind.Null, sessions[1].GetProperty("result_age_seconds").ValueKind);
    }

    [Fact]
    public async Task A_request_is_handed_out_once_also_to_two_fetches_and_after_a_restart()
    {
        await _agent.BeatAsync(Ct);
        _ = _hub.CallAsync("spawn_session", Spawn(("prompt", "x")), Ct);

        var fetches = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => _agent.FetchAsync(1, Ct)));

        var id = Assert.Single(fetches.SelectMany(f => f.GetProperty("spawn").EnumerateArray())).GetProperty("id").GetString()!;
        await using var second = new AngeliaFactory(_host.ConnectionString);
        await using var agent = new AgentDouble(second.CreateClient(), AngeliaFactory.Machine, second.WorkerKey);
        Assert.Empty((await agent.FetchAsync(0, Ct)).GetProperty("spawn").EnumerateArray());

        // What the first host handed out can still be reported to the second.
        Assert.Equal(HttpStatusCode.NoContent, await agent.ReportAsync(id, """{"status":"running"}""", Ct));
    }

    [Fact]
    public async Task A_fetch_that_fails_halfway_leaves_its_requests_for_the_next_one()
    {
        await InsertSpawnAndStopAsync();
        await ExecuteAsync("""
            CREATE FUNCTION refuse() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'no stops now'; END $$;
            CREATE TRIGGER refuse_stops BEFORE UPDATE OF stop_fetched_at ON sessions FOR EACH ROW EXECUTE FUNCTION refuse();
            """);

        await Assert.ThrowsAnyAsync<Exception>(() => _agent.FetchAsync(0, Ct));

        await ExecuteAsync("DROP TRIGGER refuse_stops ON sessions");
        await AssertHandedOutOnceAsync();
    }

    [Fact]
    public async Task A_fetch_that_is_cancelled_halfway_leaves_its_requests_for_the_next_one()
    {
        await InsertSpawnAndStopAsync();
        await using var connection = new NpgsqlConnection(_host.ConnectionString);
        await connection.OpenAsync(Ct);
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            // Holds up the statement that takes the stops, and not the one before it.
            await using var hold = new NpgsqlCommand("SELECT 1 FROM sessions WHERE id = 'ending' FOR UPDATE", connection, transaction);
            await hold.ExecuteNonQueryAsync(Ct);
            using var gone = new CancellationTokenSource();
            var fetch = _agent.FetchAsync(0, gone.Token);

            // On a connection of its own, because a transaction keeps seeing the activity of its first look.
            await using var watcher = new NpgsqlConnection(_host.ConnectionString);
            await watcher.OpenAsync(Ct);
            await using var blocked = new NpgsqlCommand("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'", watcher);
            while (await blocked.ExecuteScalarAsync(Ct) is 0L)
            {
                await Task.Delay(20, Ct);
            }

            await gone.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fetch);

            // The server notices that the agent went away while the row is still held.
            while (await blocked.ExecuteScalarAsync(Ct) is not 0L)
            {
                await Task.Delay(20, Ct);
            }
        }

        await AssertHandedOutOnceAsync();
    }

    [Fact]
    public async Task A_request_that_went_stale_during_a_restart_is_not_handed_out_and_a_silent_session_fails()
    {
        await _agent.BeatAsync(Ct);
        await ExecuteAsync("""
            INSERT INTO sessions (id, owner_sub, machine, folder, name, prompt, channel, status, started_at, spawn_fetched_at, reported_at) VALUES
              ('stale', 'user-1', 'machine-one', 'app', 'a', 'x', 'session-stale', 'starting', now() - interval '61 seconds', NULL, NULL),
              ('silent', 'user-1', 'machine-one', 'app', 'b', 'x', 'session-silent', 'starting', now() - interval '400 seconds', now() - interval '301 seconds', NULL),
              ('recent', 'user-1', 'machine-one', 'app', 'c', 'x', 'session-recent', 'starting', now() - interval '400 seconds', now() - interval '200 seconds', NULL),
              ('reported', 'user-1', 'machine-one', 'app', 'd', 'x', 'session-reported', 'starting', now() - interval '400 seconds', now() - interval '400 seconds', now() - interval '10 seconds')
            """);

        Assert.Empty((await _agent.FetchAsync(0, Ct)).GetProperty("spawn").EnumerateArray());

        var sessions = (await SessionsAsync()).ToDictionary(s => s.GetProperty("id").GetString()!, StringComparer.Ordinal);
        Assert.Equal("failed", sessions["stale"].GetProperty("status").GetString());
        Assert.Contains("did not pick up", sessions["stale"].GetProperty("error").GetString(), StringComparison.Ordinal);
        Assert.Equal("failed", sessions["silent"].GetProperty("status").GetString());
        Assert.Contains("reported nothing", sessions["silent"].GetProperty("error").GetString(), StringComparison.Ordinal);
        Assert.Equal("starting", sessions["recent"].GetProperty("status").GetString());
        Assert.Equal("starting", sessions["reported"].GetProperty("status").GetString());

        // The agent sees the process, so a late report wins over the guess.
        Assert.Equal(HttpStatusCode.NoContent, await _agent.ReportAsync("silent", """{"status":"running"}""", Ct));
        Assert.Contains(await SessionsAsync(), s => string.Equals(s.GetProperty("id").GetString(), "silent", StringComparison.Ordinal)
            && string.Equals(s.GetProperty("status").GetString(), "running", StringComparison.Ordinal)
            && s.GetProperty("error").ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task A_fetch_waits_for_a_request_and_a_fetch_that_went_away_takes_none()
    {
        await _agent.BeatAsync(Ct);
        using var gone = new CancellationTokenSource();
        var abandoned = _agent.FetchAsync(30, gone.Token);
        await Task.Delay(300, Ct);
        await gone.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);

        var fetch = _agent.FetchAsync(30, Ct);
        await Task.Delay(300, Ct);
        Assert.False(fetch.IsCompleted);
        _ = _hub.CallAsync("spawn_session", Spawn(("prompt", "x")), Ct);

        Assert.Single((await fetch).GetProperty("spawn").EnumerateArray());
    }

    private static Dictionary<string, object?> Spawn(params (string Name, object? Value)[] arguments)
    {
        var all = new Dictionary<string, object?>(StringComparer.Ordinal) { ["machine"] = AngeliaFactory.Machine, ["folder"] = "app" };
        foreach (var (name, value) in arguments)
        {
            all[name] = value;
        }

        return all;
    }

    private static string[] Tools(params string[] names) => names;

    private static Dictionary<string, object?> Id(string id) => new(StringComparer.Ordinal) { ["id"] = id };

    private async Task<IReadOnlyList<JsonElement>> SessionsAsync(string? machine = null)
    {
        var arguments = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (machine is not null)
        {
            arguments["machine"] = machine;
        }

        return [.. (await _hub.CallJsonAsync("list_sessions", arguments, Ct)).GetProperty("sessions").EnumerateArray()];
    }

    private Task InsertSpawnAndStopAsync() => ExecuteAsync("""
        INSERT INTO sessions (id, owner_sub, machine, folder, name, prompt, channel, status, spawn_fetched_at, stop_requested_at) VALUES
          ('new', 'user-1', 'machine-one', 'app', 'a', 'x', 'session-new', 'starting', NULL, NULL),
          ('ending', 'user-1', 'machine-one', 'app', 'b', 'x', 'session-ending', 'running', now(), now())
        """);

    private async Task AssertHandedOutOnceAsync()
    {
        var next = await _agent.FetchAsync(0, Ct);
        var spawn = Assert.Single(next.GetProperty("spawn").EnumerateArray());
        Assert.Equal("new", spawn.GetProperty("id").GetString());
        Assert.Empty(spawn.GetProperty("tools").EnumerateArray());
        Assert.Equal("ending", Assert.Single(next.GetProperty("stop").EnumerateArray()).GetString());

        var last = await _agent.FetchAsync(0, Ct);
        Assert.Empty(last.GetProperty("spawn").EnumerateArray());
        Assert.Empty(last.GetProperty("stop").EnumerateArray());
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_host.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>A host whose tools wait two seconds for the agent instead of half a minute.</summary>
    private sealed class SessionHost : AngeliaFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(s => s.AddSingleton(new SessionTimeouts(TimeSpan.FromSeconds(2))));
        }
    }
}
