using System.Runtime.Versioning;
using System.Text.Json;
using Angelia.NET.Agent;
using Angelia.NET.Agent.Configuration;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol.Client;
using Xunit;

namespace Angelia.NET.IntegrationTests.Agent;

/// <summary>The real agent against the real server.</summary>
[SupportedOSPlatform("linux")]
public sealed class AgentHeartbeatTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    [Fact]
    public async Task The_agent_shows_up_in_list_machines()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var settings = new AgentSettings(
            new Uri("http://localhost"),
            AngeliaFactory.Machine,
            new WorkerKey(factory.WorkerKey),
            "/usr/bin/true",
            "plan",
            2,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["docs"] = "/srv/docs", ["app"] = "/srv/app" },
            TimeSpan.FromHours(24),
            TimeSpan.FromSeconds(1));
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        AgentProgram.AddAgent(builder.Services, settings, new AgentPaths("/nowhere", "/nowhere", "/nowhere", "/nowhere"), factory.Server.CreateHandler());
        using var host = builder.Build();
        await using var hub = await factory.ConnectHubAsync("user-1", cts.Token);

        await host.StartAsync(cts.Token);

        // The first heartbeat can be late or fail, and is then tried again at the next interval.
        var machine = await MachineAsync(hub, cts.Token);
        while (!machine.GetProperty("online").GetBoolean())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(50), cts.Token);
            machine = await MachineAsync(hub, cts.Token);
        }

        Assert.Equal("app,docs", string.Join(',', machine.GetProperty("folders").EnumerateArray().Select(f => f.GetString())));
        await host.StopAsync(cts.Token);
    }

    private static async Task<JsonElement> MachineAsync(McpClient hub, CancellationToken cancellationToken)
    {
        var machines = (await hub.CallJsonAsync("list_machines", new(StringComparer.Ordinal), cancellationToken)).GetProperty("machines");
        return Assert.Single(machines.EnumerateArray(), m => string.Equals(m.GetProperty("name").GetString(), AngeliaFactory.Machine, StringComparison.Ordinal));
    }
}
