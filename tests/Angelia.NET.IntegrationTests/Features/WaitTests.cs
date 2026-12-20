using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace Angelia.NET.IntegrationTests.Features;

public sealed class WaitTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    private static string NewChannel() => "test-" + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task Wait_returns_at_once_when_messages_after_after_id_exist()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client = await factory.ConnectAsync(cts.Token);
        var channel = NewChannel();
        var first = await client.PostAsync(channel, "cloud", "one", cts.Token);
        var second = await client.PostAsync(channel, "local", "two", cts.Token);

        var watch = Stopwatch.StartNew();
        var messages = await WaitAsync(client, channel, first, 20, cts.Token);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"The wait took {watch.Elapsed}.");
        Assert.Equal([second], messages.Select(m => m.GetProperty("id").GetInt64()));
    }

    [Fact]
    public async Task Wait_returns_within_about_a_second_of_a_matching_post()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var listener = await factory.ConnectAsync(cts.Token);
        await using var poster = await factory.ConnectAsync(cts.Token);
        var channel = NewChannel();
        var before = await poster.PostAsync(channel, "cloud", "before", cts.Token);

        var wait = WaitAsync(listener, channel, before, 20, cts.Token);
        await Task.Delay(500, cts.Token);
        Assert.False(wait.IsCompleted);
        await poster.PostAsync(NewChannel(), "other", "another channel", cts.Token);
        var posted = Stopwatch.StartNew();
        var id = await poster.PostAsync(channel, "local", "wake up", cts.Token);
        var messages = await wait;

        Assert.True(posted.Elapsed < TimeSpan.FromSeconds(1.5), $"The wait returned {posted.Elapsed} after the post.");
        var message = Assert.Single(messages);
        Assert.Equal(id, message.GetProperty("id").GetInt64());
        Assert.Equal("wake up", message.GetProperty("body").GetString());
    }

    [Fact]
    public async Task Wait_returns_an_empty_list_when_the_timeout_runs_out()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client = await factory.ConnectAsync(cts.Token);

        var watch = Stopwatch.StartNew();
        var messages = await WaitAsync(client, NewChannel(), 0, 1, cts.Token);

        Assert.Empty(messages);
        Assert.InRange(watch.Elapsed, TimeSpan.FromSeconds(0.9), TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public async Task Wait_clamps_a_timeout_below_1_to_1_second(int timeoutSeconds)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client = await factory.ConnectAsync(cts.Token);

        var watch = Stopwatch.StartNew();
        var messages = await WaitAsync(client, NewChannel(), 0, timeoutSeconds, cts.Token);

        Assert.Empty(messages);
        Assert.InRange(watch.Elapsed, TimeSpan.FromSeconds(0.9), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Wait_clamps_a_timeout_above_50_to_50_seconds_and_defaults_to_30()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client = await factory.ConnectAsync(cts.Token);
        var schema = (await client.ListToolsAsync(cancellationToken: cts.Token))
            .Single(t => string.Equals(t.Name, "wait", StringComparison.Ordinal)).JsonSchema;
        var timeout = schema.GetProperty("properties").GetProperty("timeout_seconds");

        Assert.Equal(30, timeout.GetProperty("default").GetInt32());
        Assert.Equal(1, timeout.GetProperty("minimum").GetInt32());
        Assert.Equal(50, timeout.GetProperty("maximum").GetInt32());
        Assert.Equal(TimeSpan.FromSeconds(50), Angelia.NET.Features.Wait.WaitQuery.ClampTimeout(500));
        Assert.Equal(TimeSpan.FromSeconds(30), Angelia.NET.Features.Wait.WaitQuery.ClampTimeout(Angelia.NET.Features.Wait.WaitQuery.DefaultTimeoutSeconds));
    }

    [Fact]
    public async Task Wait_with_a_blank_channel_is_a_tool_error()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client = await factory.ConnectAsync(cts.Token);

        var result = await client.CallAsync("wait", new(StringComparer.Ordinal) { ["channel"] = " ", ["after_id"] = 0 }, cts.Token);

        Assert.True(result.IsError);
        Assert.Equal("'channel' must not be empty.", result.Text());
    }

    [Fact]
    public async Task A_client_that_disconnects_ends_the_wait_without_an_error_in_the_log()
    {
        using var http = factory.CreateClient();
        using var disconnect = new CancellationTokenSource();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"wait\",\"arguments\":{\"channel\":\"" + NewChannel() + "\",\"timeout_seconds\":30}}}",
                System.Text.Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", factory.Secret);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");

        var call = http.SendAsync(request, disconnect.Token);
        await Task.Delay(500);
        Assert.False(call.IsCompleted);
        await disconnect.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        await Task.Delay(500);

        Assert.DoesNotContain(factory.Logs, l => l.Level >= Microsoft.Extensions.Logging.LogLevel.Error);
    }

    private static async Task<IReadOnlyList<JsonElement>> WaitAsync(
        ModelContextProtocol.Client.McpClient client, string channel, long afterId, int timeoutSeconds, CancellationToken ct)
    {
        var json = await client.CallJsonAsync(
            "wait",
            new(StringComparer.Ordinal) { ["channel"] = channel, ["after_id"] = afterId, ["timeout_seconds"] = timeoutSeconds },
            ct);
        return [.. json.GetProperty("messages").EnumerateArray()];
    }
}
