using System.Diagnostics;
using Angelia.NET.Agent.Configuration;
using Angelia.NET.Agent.Sessions;
using Xunit;

namespace Angelia.NET.Agent.Tests.Sessions;

/// <summary>Whether Claude Code is ready, with a stand-in for its commands that answers as docs/agent-notes.md observed.</summary>
[Collection(nameof(ChangesEnvironment))]
public sealed class ClaudeCheckTests : IDisposable
{
    private static readonly string[] Commands = ["auth status", "mcp list --json", "mcp list", "plugin list --json"];

    private readonly StandIn _claude = new();
    private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(60));

    public void Dispose()
    {
        _claude.Dispose();
        _cts.Dispose();
    }

    [Fact]
    public async Task A_machine_that_is_ready_has_every_point_in_order()
    {
        var points = await new SessionCheck(new FolderCheck(new FolderTrust(_claude.Paths), StandIn.Timings), Check()).RunAsync("app", SessionFolder.Find(Settings(), "app"), [], _cts.Token);

        Assert.Equal(
            "folder, folder_trust, git_clone, git_remote, claude_sign_in, permission_mode, mcp_servers, angelia, plugins",
            string.Join(", ", points.Select(p => p.Name)));
        Assert.All(points, p => Assert.Equal(CheckPoint.Ok(p.Name), p));
    }

    [Fact]
    public async Task Without_the_folder_only_the_permission_mode_is_checked()
    {
        var points = await new SessionCheck(new FolderCheck(new FolderTrust(_claude.Paths), StandIn.Timings), Check("plan")).RunAsync("docs", SessionFolder.Find(Settings(), "docs"), ["github", "x"], _cts.Token);

        Assert.Equal("folder, permission_mode", string.Join(", ", points.Where(p => string.Equals(p.Outcome, "failed", StringComparison.Ordinal)).Select(p => p.Name)));
        Assert.Equal(9, points.Count(p => string.Equals(p.Outcome, "not_checked", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_folder_that_is_not_trusted_fails_and_what_Claude_Code_says_is_still_checked()
    {
        _claude.Trust();
        _claude.Answer("auth status", """{"loggedIn":false}""", 1);

        var points = await new SessionCheck(new FolderCheck(new FolderTrust(_claude.Paths), StandIn.Timings), Check()).RunAsync("app", SessionFolder.Find(Settings(), "app"), [], _cts.Token);

        Assert.Equal(
            "folder ok, folder_trust failed, git_clone ok, git_remote not_checked, claude_sign_in failed, permission_mode ok, mcp_servers ok, angelia ok, plugins ok",
            Outcomes(points));
    }

    [Theory]
    [InlineData("""{"loggedIn":false,"authMethod":"none"}""", 1)]
    [InlineData("""{"loggedIn":false,"authMethod":"claude.ai"}""", 0)]
    [InlineData("""{"loggedIn":true,"authMethod":"claude.ai"}""", 1)]
    [InlineData("""{"loggedIn":true,"authMethod":"api_key","apiKeySource":"ANTHROPIC_API_KEY"}""", 0)]
    [InlineData("""{"loggedIn":true,"authMethod":"oauth_token"}""", 0)]
    [InlineData("""{"loggedIn":"true","authMethod":"claude.ai"}""", 0)]
    [InlineData("""{"loggedIn":true}""", 0)]
    [InlineData("""[true]""", 0)]
    [InlineData("Signed in.", 0)]
    [InlineData("", 0)]
    public async Task Anything_but_a_sign_in_to_claude_ai_fails(string output, int exitCode)
    {
        _claude.Answer("auth status", output, exitCode);

        Assert.Contains("claude auth login", await OnlyFailureAsync("claude_sign_in"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("auto", true)]
    [InlineData("dontAsk", true)]
    [InlineData("bypassPermissions", true)]
    [InlineData("acceptEdits", false)]
    [InlineData("manual", false)]
    [InlineData("plan", false)]
    public async Task A_permission_mode_that_asks_fails(string mode, bool ok)
    {
        if (ok)
        {
            Assert.DoesNotContain(await RunAsync(mode), p => p.Advice is not null);
        }
        else
        {
            Assert.Contains($"mode {mode} asks", await OnlyFailureAsync("permission_mode", mode), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Servers_that_wait_for_approval_fail_by_name()
    {
        const string connected = """{"name":"a","type":"http","displayUrl":"http://localhost/mcp","state":"connected"}""";
        _claude.Answer("mcp list --json", $$"""
            {{connected}}
            {"name":"first one","type":"stdio","state":"pending-approval"}
            {"name":"b","type":"stdio","state":"failed"}
            {"name":"second","type":"http","displayUrl":"http://example.com","state":"pending-approval"}
            """);

        Assert.Contains("approval in the folder 'app': first one, second.", await OnlyFailureAsync("mcp_servers"), StringComparison.Ordinal);

        // The names come from a file in the folder, so there is a limit to what they can fill.
        _claude.Answer("mcp list --json", connected + string.Concat(Enumerable.Range(0, 12).Select(i => $$"""{{'\n'}}{"name":"{{i}}\n{{new string('x', 100)}}","state":"pending-approval"}""")));
        var advice = await OnlyFailureAsync("mcp_servers");
        Assert.Contains("0?xxx", advice, StringComparison.Ordinal);
        Assert.Contains("and 2 more", advice, StringComparison.Ordinal);
        Assert.InRange(advice.Length, 600, 850);
    }

    [Theory]
    [InlineData("http://localhost/mcp", "connected", true)]
    [InlineData("https://LOCALHOST:8443/other", "connected", true)]
    [InlineData("http://localhost/mcp", "needs-auth", false)]
    [InlineData("http://localhost/mcp", "failed", false)]
    [InlineData("http://localhost/mcp", "not-checked", false)]
    [InlineData("http://localhost.example.com/mcp", "connected", false)]
    [InlineData("http://example.com/localhost", "connected", false)]
    [InlineData("http://localhost@example.com/", "connected", false)]
    [InlineData("localhost", "connected", false)]
    public async Task Angelia_is_the_connected_server_with_the_host_of_the_config(string url, string state, bool ok)
    {
        _claude.Answer("mcp list --json", $$"""{"name":"angelia","type":"http","displayUrl":"{{url}}","state":"{{state}}"}""");

        Assert.Equal(ok, (await RunAsync()).All(p => p.Advice is null));
        if (!ok)
        {
            Assert.Contains("address of this Angelia server", await OnlyFailureAsync("angelia"), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("claude.ai My MCP: http://localhost/mcp - ✔ Connected", "connected", true)]
    [InlineData("claude.ai My MCP: http://localhost/mcp - ✔ Connected", "needs-auth", false)]
    [InlineData("claude.ai My MCP: https://example.com/mcp - ✔ Connected", "connected", false)]
    [InlineData("claude.ai My MCP 2: http://localhost/mcp - ✔ Connected", "connected", false)]
    [InlineData("claude.ai My MCP: http://localhost/mcp - ✔\nclaude.ai My MCP: http://localhost/mcp - ✔", "connected", false)]
    [InlineData("claude.ai My MCP", "connected", false)]
    public async Task The_address_of_a_connector_comes_from_the_list_for_people(string list, string state, bool ok)
    {
        _claude.Answer("mcp list --json", $$"""{"name":"claude.ai My MCP","type":"claudeai-proxy","state":"{{state}}"}""");
        _claude.Answer("mcp list", "Checking MCP server health…\n\n" + list);

        Assert.Equal(ok, (await RunAsync()).All(p => p.Advice is null));
    }

    [Theory]
    [InlineData("""[{"id":"unattended@a","enabled":true},{"id":"ci-watch@a","enabled":false},{"id":"coderabbit-merge-2@a","enabled":true}]""", "enabled: ci-watch, coderabbit-merge.")]
    [InlineData("""[{"id":"ci-watch@a","enabled":true},{"id":"coderabbit-merge@a","enabled":true}]""", "enabled: unattended.")]
    [InlineData("""[1,{"id":2,"enabled":true}]""", "enabled: unattended, ci-watch, coderabbit-merge.")]
    [InlineData("{}", "enabled: unattended, ci-watch, coderabbit-merge.")]
    [InlineData("""[{"id":"\ud800","enabled":true}]""", "enabled: unattended, ci-watch, coderabbit-merge.")]
    [InlineData("No plugins", "enabled: unattended, ci-watch, coderabbit-merge.")]
    public async Task Each_plugin_that_is_missing_or_disabled_is_named(string output, string expected)
    {
        _claude.Answer("plugin list --json", output);

        Assert.Contains(expected, await OnlyFailureAsync("plugins"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_plugin_that_is_listed_twice_counts_when_it_is_enabled_once()
    {
        _claude.Answer("plugin list --json", """[{"id":"unattended@a","enabled":false},{"id":"unattended@b","enabled":true},{"id":"ci-watch@a","enabled":true},{"id":"coderabbit-merge@a","enabled":true}]""");

        Assert.DoesNotContain(await RunAsync(), p => p.Advice is not null);
    }

    [Fact]
    public async Task A_tool_is_a_connected_server_with_that_name_whatever_its_case()
    {
        _claude.Answer("mcp list --json", """
            {"name":"angelia","type":"http","displayUrl":"http://localhost/mcp","state":"connected"}
            {"name":"claude.ai My Mail","type":"claudeai-proxy","state":"connected"}
            {"name":"Tracker","type":"stdio","state":"connected"}
            {"name":"claude.ai Calendar","type":"claudeai-proxy","state":"needs-auth"}
            """);

        var points = await Check().RunAsync("app", _claude.Folder, ["my mail", "claude.ai MY MAIL", "tracker", "calendar", "track", "$(touch pwned)", "--help"], _cts.Token);

        Assert.Equal(
            "tool:my mail ok, tool:claude.ai MY MAIL ok, tool:tracker ok, tool:calendar failed, tool:track failed, tool:$(touch pwned) failed, tool:--help failed",
            Outcomes([.. points.Skip(5)]));
        Assert.Contains("the name calendar.", points[8].Advice, StringComparison.Ordinal);
        Assert.Equal("", StandIn.Git(_claude.Folder, "status", "--porcelain"));
    }

    [Theory]
    [InlineData("exit 0", true)]
    [InlineData("exit 1", false)]
    [InlineData("sleep 600", false)]
    [InlineData(null, false)]
    public async Task GitHub_is_in_order_when_gh_is_signed_in(string? script, bool ok)
    {
        // A PATH with nothing but a stand-in for gh, and what that needs.
        var bin = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(_claude.Claude)!, "bin")).FullName;
        foreach (var command in new[] { "cat", "sleep" })
        {
            File.CreateSymbolicLink(Path.Combine(bin, command), "/bin/" + command);
        }

        if (script is not null)
        {
            var gh = Path.Combine(bin, "gh");
            await File.WriteAllTextAsync(gh, $"#!/bin/bash\n[ \"$*\" = 'api --hostname github.com --silent rate_limit' ] || exit 9\n{script}\n", _cts.Token);
            File.SetUnixFileMode(gh, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var path = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", bin);
        IReadOnlyList<CheckPoint> points;
        try
        {
            points = await Check(timings: StandIn.Timings with { Command = TimeSpan.FromSeconds(2) }).RunAsync("app", _claude.Folder, ["GitHub"], _cts.Token);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", path);
        }

        Assert.Equal("tool:GitHub " + (ok ? "ok" : "failed"), Outcomes([points[5]]));
        Assert.Equal(!ok, points[5].Advice?.Contains("gh auth login", StringComparison.Ordinal) ?? false);
    }

    [Theory]
    [InlineData("exit 1")]
    [InlineData("echo 'not JSON'")]
    [InlineData("""echo '{"name":"a"}'""")]
    [InlineData("echo 1")]
    [InlineData("""echo '{"name":"\ud800","state":"connected"}'""")]
    public async Task A_list_of_servers_that_cannot_be_read_fails_what_depends_on_it(string script)
    {
        _claude.AnswerWith("mcp list --json", script + "; exit");

        Assert.Equal("claude_sign_in ok, permission_mode ok, mcp_servers failed, angelia failed, plugins ok", Outcomes(await RunAsync()));
    }

    [Fact]
    public async Task Commands_that_do_not_answer_run_next_to_each_other_and_fail_in_time()
    {
        var seconds = Random.Shared.Next(100_000, 900_000).ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var command in Commands)
        {
            _claude.AnswerWith(command, $"sleep {seconds}");
        }

        var clock = Stopwatch.StartNew();
        var points = await Check(timings: StandIn.Timings with { Command = TimeSpan.FromSeconds(2) }).RunAsync("app", _claude.Folder, [], _cts.Token);

        Assert.InRange(clock.Elapsed, TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(5));
        Assert.Equal("claude_sign_in failed, permission_mode ok, mcp_servers failed, angelia failed, plugins failed", Outcomes(points));
        while (StandIn.WithArgument(seconds).Count > 0)
        {
            await Task.Delay(20, _cts.Token);
        }
    }

    [Fact]
    public async Task A_command_that_cannot_be_started_fails_its_points()
    {
        await File.WriteAllTextAsync(_claude.Claude, "#!/does/not/exist\n", _cts.Token);

        Assert.Equal("claude_sign_in failed, permission_mode ok, mcp_servers failed, angelia failed, plugins failed", Outcomes(await RunAsync()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("/a/folder of its own")]
    public async Task A_command_runs_in_the_folder_with_the_Claude_folder_of_a_session_and_without_the_key(string? claudeConfigDir)
    {
        foreach (var command in Commands)
        {
            _claude.AnswerWith(command, $"env > \"$root/{command}.env\"; pwd > \"$root/{command}.pwd\"");
        }

        Environment.SetEnvironmentVariable(AgentConfigFile.KeyVariable, "key-that-must-not-be-shown");
        var tmux = Environment.GetEnvironmentVariable("TMUX");
        Environment.SetEnvironmentVariable("TMUX", "/nowhere,1,0");
        try
        {
            await new ClaudeCheck(Settings(), _claude.Paths with { ClaudeConfigDir = claudeConfigDir }, StandIn.Timings).RunAsync("app", _claude.Folder, [], _cts.Token);
        }
        finally
        {
            Environment.SetEnvironmentVariable(AgentConfigFile.KeyVariable, null);
            Environment.SetEnvironmentVariable("TMUX", tmux);
        }

        foreach (var command in Commands)
        {
            var file = Path.Combine(Path.GetDirectoryName(_claude.Folder)!, command);
            var environment = await File.ReadAllLinesAsync(file + ".env", _cts.Token);
            Assert.DoesNotContain(environment, v => v.Contains("key-that-must-not-be-shown", StringComparison.Ordinal) || v.StartsWith("TMUX=", StringComparison.Ordinal));
            Assert.Equal(
                claudeConfigDir is null ? "" : "CLAUDE_CONFIG_DIR=" + claudeConfigDir,
                string.Join('\n', environment.Where(v => v.StartsWith("CLAUDE_CONFIG_DIR=", StringComparison.Ordinal))));
            Assert.Equal(_claude.Folder + "\n", await File.ReadAllTextAsync(file + ".pwd", _cts.Token));
        }
    }

    private AgentSettings Settings(string mode = "auto") => _claude.Settings() with { PermissionMode = mode };

    private ClaudeCheck Check(string mode = "auto", SessionTimings? timings = null) => new(Settings(mode), _claude.Paths, timings ?? StandIn.Timings);

    private Task<IReadOnlyList<CheckPoint>> RunAsync(string mode = "auto") => Check(mode).RunAsync("app", _claude.Folder, [], _cts.Token);

    /// <summary>The advice of the one point that failed, which must be <paramref name="name"/>.</summary>
    private async Task<string> OnlyFailureAsync(string name, string mode = "auto")
    {
        var points = await RunAsync(mode);
        var failed = Assert.Single(points, p => string.Equals(p.Outcome, "failed", StringComparison.Ordinal));
        Assert.Equal(name, failed.Name);
        Assert.DoesNotContain(Path.GetDirectoryName(_claude.Folder)!, failed.Advice, StringComparison.Ordinal);
        return failed.Advice!;
    }

    private static string Outcomes(IReadOnlyList<CheckPoint> points) => string.Join(", ", points.Select(p => $"{p.Name} {p.Outcome}"));
}
