using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using Xunit;

namespace Angelia.NET.IntegrationTests.Workers;

/// <summary>The heartbeat of an agent and what <c>list_machines</c> makes of it.</summary>
public sealed class HeartbeatTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    [Fact]
    public async Task A_machine_is_online_from_its_heartbeat_until_three_intervals_passed()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        var time = new ManualTime();
        await using var host = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(time)));
        using var http = host.CreateClient();
        await using var hub = await ConnectHubAsync(host, ct);

        Assert.Equal([(AngeliaFactory.Machine, false, ""), (AngeliaFactory.OtherMachine, false, "")], await MachinesAsync(hub, ct));

        using var beat = await http.PostWorkerAsync(AngeliaFactory.Machine, "heartbeat", WorkerRequests.Heartbeat, factory.WorkerKey, ct);
        Assert.Equal(HttpStatusCode.NoContent, beat.StatusCode);
        Assert.Equal([(AngeliaFactory.Machine, true, "app,docs"), (AngeliaFactory.OtherMachine, false, "")], await MachinesAsync(hub, ct));

        time.Advance(TimeSpan.FromSeconds(44));
        Assert.Equal((AngeliaFactory.Machine, true, "app,docs"), (await MachinesAsync(hub, ct))[0]);

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal((AngeliaFactory.Machine, false, "app,docs"), (await MachinesAsync(hub, ct))[0]);

        using var again = await http.PostWorkerAsync(AngeliaFactory.Machine, "heartbeat", """{"folders":["new"],"max_sessions":2,"interval_seconds":1}""", factory.WorkerKey, ct);
        Assert.Equal((AngeliaFactory.Machine, true, "new"), (await MachinesAsync(hub, ct))[0]);
    }

    [Theory]
    [InlineData("""{"folders":[],"max_sessions":2,"interval_seconds":15}""", "'folders'")]
    [InlineData("""{"folders":["a b"],"max_sessions":2,"interval_seconds":15}""", "'folders'")]
    [InlineData("""{"folders":["../etc"],"max_sessions":2,"interval_seconds":15}""", "'folders'")]
    [InlineData("""{"folders":["app"],"max_sessions":2,"interval_seconds":0}""", "'interval_seconds'")]
    [InlineData("""{"folders":["app"],"max_sessions":2,"interval_seconds":301}""", "'interval_seconds'")]
    [InlineData("""{"folders":["app"],"max_sessions":0,"interval_seconds":15}""", "'max_sessions'")]
    [InlineData("""{"folders":["app"],"max_sessions":101,"interval_seconds":15}""", "'max_sessions'")]
    [InlineData("""{"folders":["app"],"interval_seconds":15}""", "not the JSON")]
    [InlineData("""{"folders":["app"],"max_sessions":2}""", "not the JSON")]
    [InlineData("""{"folders":null,"max_sessions":2,"interval_seconds":15}""", "not the JSON")]
    [InlineData("""{"folders":[null],"max_sessions":2,"interval_seconds":15}""", "'folders'")]
    [InlineData("""null""", "not the JSON")]
    [InlineData("""{""", "not the JSON")]
    public async Task An_invalid_heartbeat_gets_400_with_the_reason(string json, string reason)
    {
        using var http = factory.CreateClient();

        using var response = await http.PostWorkerAsync(AngeliaFactory.Machine, "heartbeat", json, factory.WorkerKey);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(reason, JsonElement.Parse(await response.Content.ReadAsStringAsync()).GetProperty("error").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_heartbeat_in_an_unknown_character_set_gets_400()
    {
        using var http = factory.CreateClient();

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/workers/{AngeliaFactory.Machine}/heartbeat", UriKind.Relative))
        {
            Content = new StringContent(WorkerRequests.Heartbeat),
        };
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json; charset=invalid");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", factory.WorkerKey);

        using var response = await http.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<McpClient> ConnectHubAsync(WebApplicationFactory<Program> host, CancellationToken ct)
    {
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(host.Server.BaseAddress, "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>(StringComparer.Ordinal) { ["Authorization"] = "Bearer " + factory.Identity.CreateHubToken() },
            },
            host.CreateClient(),
            ownsHttpClient: true);
        return await McpClient.CreateAsync(transport, cancellationToken: ct);
    }

    private static async Task<IReadOnlyList<(string Name, bool Online, string Folders)>> MachinesAsync(McpClient hub, CancellationToken ct) =>
        [.. (await hub.CallJsonAsync("list_machines", new(StringComparer.Ordinal), ct)).GetProperty("machines").EnumerateArray().Select(m => (
            m.GetProperty("name").GetString()!,
            m.GetProperty("online").GetBoolean(),
            string.Join(',', m.GetProperty("folders").EnumerateArray().Select(f => f.GetString()))))];
}
