using System.Net;
using System.Text;
using Angelia.NET.Agent.Configuration;
using Angelia.NET.Agent.Server;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Angelia.NET.Agent.Tests.Server;

public sealed class HeartbeatServiceTests
{
    private const string Key = "key-that-must-not-be-shown";

    [Fact]
    public async Task It_reports_the_folder_keys_with_the_worker_key()
    {
        using var server = new FakeServer(_ => Fine());

        await RunAsync(server, () => server.Requests.Count >= 2);

        var (address, authorization, body) = server.Requests.First();
        Assert.Equal("http://localhost:8080/workers/machine-one/heartbeat", address.AbsoluteUri);
        Assert.Equal("Bearer " + Key, authorization);
        Assert.Equal("""{"folders":["app","docs"],"max_sessions":2,"interval_seconds":1}""", body);
    }

    [Fact]
    public async Task It_goes_on_through_an_outage_and_logs_each_change_once_without_the_key()
    {
        using var server = new FakeServer(n => n switch
        {
            1 or 2 => throw new HttpRequestException("Connection refused"),
            3 => new HttpResponseMessage(HttpStatusCode.Unauthorized),
            4 => new HttpResponseMessage(HttpStatusCode.BadGateway),
            _ => Fine(),
        });

        var lines = await RunAsync(server, () => server.Requests.Count >= 6);

        Assert.Single(lines, l => l.Contains("Connection refused", StringComparison.Ordinal));
        Assert.Single(lines, l => l.Contains("does not know this worker key", StringComparison.Ordinal));
        Assert.Single(lines, l => l.Contains("status 502", StringComparison.Ordinal));
        Assert.Single(lines, l => l.Contains("The heartbeat works", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains(Key, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_redirect_is_not_followed()
    {
        using var handler = Assert.IsType<SocketsHttpHandler>(ServerConnection.CreateHandler(new Uri("http://localhost")));

        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseProxy);
        using var https = Assert.IsType<SocketsHttpHandler>(ServerConnection.CreateHandler(new Uri("https://angelia.example.com")));
        Assert.True(https.UseProxy);

        using var server = new FakeServer(_ => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://other.example.com") } });
        var lines = await RunAsync(server, () => server.Requests.Count >= 2);
        Assert.Single(lines, l => l.Contains("status 302", StringComparison.Ordinal));
        Assert.All(server.Requests, r => Assert.Equal("localhost", r.Address.Host));
    }

    private static HttpResponseMessage Fine() => new(HttpStatusCode.OK)
    {
        Content = new StringContent("""{"sessions":[]}""", Encoding.UTF8, "application/json"),
    };

    private static async Task<IReadOnlyCollection<string>> RunAsync(FakeServer server, Func<bool> until)
    {
        var settings = new AgentSettings(
            new Uri("http://localhost:8080"),
            "machine-one",
            new WorkerKey(Key),
            "/usr/bin/true",
            "plan",
            2,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["docs"] = "/srv/docs", ["app"] = "/srv/app" },
            TimeSpan.FromHours(24),
            TimeSpan.FromSeconds(1));
        using var log = new LogLines();
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Logging.SetMinimumLevel(LogLevel.Trace).AddProvider(log);
        AgentProgram.AddAgent(builder.Services, settings, new AgentPaths("/nowhere", "/nowhere", "/nowhere", "/nowhere"), server);
        using var host = builder.Build();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await host.StartAsync(deadline.Token);
        while (!until())
        {
            await Task.Delay(50, deadline.Token);
        }

        await host.StopAsync(deadline.Token);
        return log.Lines;
    }
}
