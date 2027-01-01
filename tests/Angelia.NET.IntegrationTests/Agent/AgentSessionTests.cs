using System.Runtime.Versioning;
using Angelia.NET.Agent;
using Angelia.NET.Agent.Tests.Sessions;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol.Client;
using Xunit;

namespace Angelia.NET.IntegrationTests.Agent;

/// <summary>A hub, the real server, the real agent and tmux, with a stand-in for the <c>claude</c> command only.</summary>
[SupportedOSPlatform("linux")]
public sealed class AgentSessionTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>, IDisposable
{
    private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(60));
    private readonly StandIn _claude = new();

    public void Dispose()
    {
        _claude.Dispose();
        _cts.Dispose();
    }

    [Fact]
    public async Task A_hub_starts_a_session_on_the_machine_and_stops_it()
    {
        using var agent = BuildAgent();
        await agent.StartAsync(_cts.Token);
        await using var hub = await factory.ConnectHubAsync("user-1", _cts.Token);
        await Task.Delay(TimeSpan.FromSeconds(1), _cts.Token);

        var spawned = await hub.CallJsonAsync("spawn_session", Arguments(("goal", "--the build\n/is \"green\";")), _cts.Token);

        var id = spawned.GetProperty("id").GetString()!;
        Assert.Equal("running", spawned.GetProperty("status").GetString());
        Assert.EndsWith("\n\n--the build\n/is \"green\";", _claude.Arguments(id)[^1], StringComparison.Ordinal);
        Assert.Contains(spawned.GetProperty("channel").GetString()!, _claude.Arguments(id)[^1], StringComparison.Ordinal);
        var listed = Assert.Single((await hub.CallJsonAsync("list_sessions", new(StringComparer.Ordinal), _cts.Token)).GetProperty("sessions").EnumerateArray());
        Assert.Equal("https://claude.ai/code/session_test", listed.GetProperty("link").GetString());

        await File.WriteAllTextAsync(Path.Combine(_claude.Worktree(id), "new"), "", _cts.Token);
        var stopped = await hub.CallJsonAsync("stop_session", new(StringComparer.Ordinal) { ["id"] = id }, _cts.Token);

        Assert.Equal("stopped", stopped.GetProperty("status").GetString());
        Assert.Empty(StandIn.Processes(id));
        var ended = Assert.Single((await hub.CallJsonAsync("list_sessions", new(StringComparer.Ordinal), _cts.Token)).GetProperty("sessions").EnumerateArray());
        Assert.True(ended.GetProperty("worktree_kept").GetBoolean());

        _claude.Trust();
        var refused = await hub.CallAsync("spawn_session", Arguments(("prompt", "x")), _cts.Token);
        Assert.True(refused.IsError);
        Assert.Contains("trust of the folder 'app' is not accepted", refused.Text(), StringComparison.Ordinal);
        await agent.StopAsync(_cts.Token);
    }

    [Fact]
    public async Task A_session_outlives_the_agent_and_is_stopped_after_its_result_timed_out()
    {
        await using var hub = await factory.ConnectHubAsync("user-2", _cts.Token);
        string id;
        string channel;
        using (var first = BuildAgent())
        {
            await first.StartAsync(_cts.Token);
            await Task.Delay(TimeSpan.FromSeconds(1), _cts.Token);
            var spawned = await hub.CallJsonAsync("spawn_session", Arguments(("goal", "x")), _cts.Token);
            id = spawned.GetProperty("id").GetString()!;
            channel = spawned.GetProperty("channel").GetString()!;
            await first.StopAsync(_cts.Token);
        }

        using var second = BuildAgent(TimeSpan.FromSeconds(3));
        await second.StartAsync(_cts.Token);
        await Task.Delay(TimeSpan.FromSeconds(4), _cts.Token);
        Assert.Equal("running", await StatusAsync(hub, id));

        await hub.PostAsync(channel, "worker", "Result: done", _cts.Token);
        Assert.Equal("running", await StatusAsync(hub, id));
        while (!string.Equals(await StatusAsync(hub, id), "stopped", StringComparison.Ordinal))
        {
            await Task.Delay(100, _cts.Token);
        }

        Assert.Empty(StandIn.Processes(id));
        await second.StopAsync(_cts.Token);
    }

    private async Task<string?> StatusAsync(McpClient hub, string id) =>
        (await hub.CallJsonAsync("list_sessions", new(StringComparer.Ordinal), _cts.Token)).GetProperty("sessions").EnumerateArray()
            .Single(s => string.Equals(s.GetProperty("id").GetString(), id, StringComparison.Ordinal)).GetProperty("status").GetString();

    private static Dictionary<string, object?> Arguments((string Name, string Value) task) =>
        new(StringComparer.Ordinal) { ["machine"] = AngeliaFactory.Machine, ["folder"] = "app", [task.Name] = task.Value };

    private IHost BuildAgent(TimeSpan? resultTimeout = null)
    {
        var settings = _claude.Settings(new Uri("http://localhost"), AngeliaFactory.Machine, factory.WorkerKey);
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        AgentProgram.AddAgent(
            builder.Services, settings with { ResultTimeout = resultTimeout ?? settings.ResultTimeout }, _claude.Paths, factory.Server.CreateHandler());
        return builder.Build();
    }
}
