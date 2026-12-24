using System.Diagnostics;
using Angelia.NET.Features.Inbox;
using Xunit;

namespace Angelia.NET.IntegrationTests.Features.DirectMessages;

public sealed class DirectMessageInboxTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    private static string NewInbox() => "inbox-" + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task An_empty_inbox_returns_no_messages_and_a_newest_id_of_0()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client = await factory.ConnectAsync(cts.Token);

        var (messages, newestId) = await client.InboxAsync(NewInbox(), cts.Token);

        Assert.Empty(messages);
        Assert.Equal(0, newestId);
    }

    [Fact]
    public async Task Inbox_returns_at_most_50_oldest_first_with_the_id_of_the_newest_message()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = cts.Token;
        await using var client = await factory.ConnectAsync(ct);
        var inbox = NewInbox();
        var sent = new List<long>();
        for (var i = 0; i < 55; i++)
        {
            sent.Add(await client.SendAsync(inbox, "cloud", $"message {i}", ct));
        }

        var watch = Stopwatch.StartNew();
        var (messages, newestId) = await client.InboxAsync(inbox, ct);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"The inbox took {watch.Elapsed}.");
        Assert.Equal(sent.Take(InboxQuery.BatchSize), messages.Ids());
        Assert.Equal(sent[^1], newestId);
    }

    [Fact]
    public async Task The_inbox_has_no_limit_argument_and_its_timeout_runs_from_0_to_50_with_0_as_default()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client = await factory.ConnectAsync(cts.Token);
        var schema = (await client.ListToolsAsync(cancellationToken: cts.Token))
            .Single(t => string.Equals(t.Name, "inbox", StringComparison.Ordinal)).JsonSchema;
        var properties = schema.GetProperty("properties");
        var timeout = properties.GetProperty("timeout_seconds");

        Assert.False(properties.TryGetProperty("limit", out _));
        Assert.Equal(0, timeout.GetProperty("default").GetInt32());
        Assert.Equal(0, timeout.GetProperty("minimum").GetInt32());
        Assert.Equal(50, timeout.GetProperty("maximum").GetInt32());
        Assert.Equal(TimeSpan.FromSeconds(50), InboxQuery.ClampTimeout(500));
        Assert.Equal(TimeSpan.Zero, InboxQuery.ClampTimeout(-5));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-10)]
    public async Task Without_a_timeout_above_0_an_empty_inbox_returns_at_once(int? timeoutSeconds)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client = await factory.ConnectAsync(cts.Token);

        var watch = Stopwatch.StartNew();
        var (messages, _) = await client.InboxAsync(NewInbox(), cts.Token, timeoutSeconds: timeoutSeconds);

        Assert.Empty(messages);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(0.9), $"The inbox took {watch.Elapsed}.");
    }

    [Fact]
    public async Task With_a_timeout_it_returns_at_once_when_messages_are_there()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        await using var client = await factory.ConnectAsync(ct);
        var inbox = NewInbox();
        var id = await client.SendAsync(inbox, "cloud", "waiting", ct);

        var watch = Stopwatch.StartNew();
        var (messages, _) = await client.InboxAsync(inbox, ct, timeoutSeconds: 20);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"The inbox took {watch.Elapsed}.");
        Assert.Equal([id], messages.Ids());
    }

    [Fact]
    public async Task With_a_timeout_it_returns_within_about_a_second_of_a_matching_send()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        await using var listener = await factory.ConnectAsync(ct);
        await using var sender = await factory.ConnectAsync(ct);
        var inbox = NewInbox();

        var call = listener.InboxAsync(inbox, ct, timeoutSeconds: 20);
        await Task.Delay(500, ct);
        Assert.False(call.IsCompleted);
        await sender.SendAsync(NewInbox(), "other", "another inbox", ct);
        await sender.SendAsync(inbox, "other", "another subject", ct, subject: "someone-else");
        var sent = Stopwatch.StartNew();
        var id = await sender.SendAsync(inbox, "local", "wake up", ct);
        var (messages, newestId) = await call;

        Assert.True(sent.Elapsed < TimeSpan.FromSeconds(1.5), $"The inbox returned {sent.Elapsed} after the send.");
        Assert.Equal([id], messages.Ids());
        Assert.Equal(id, newestId);
    }

    [Fact]
    public async Task With_a_timeout_it_returns_an_empty_list_when_the_time_runs_out()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client = await factory.ConnectAsync(cts.Token);

        var watch = Stopwatch.StartNew();
        var (messages, newestId) = await client.InboxAsync(NewInbox(), cts.Token, timeoutSeconds: 1);

        Assert.Empty(messages);
        Assert.Equal(0, newestId);
        Assert.InRange(watch.Elapsed, TimeSpan.FromSeconds(0.9), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Inbox_with_a_blank_name_is_a_tool_error()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client = await factory.ConnectAsync(cts.Token);

        var result = await client.CallAsync("inbox", new(StringComparer.Ordinal) { ["name"] = " " }, cts.Token);

        Assert.True(result.IsError);
        Assert.Equal("'name' must not be empty.", result.Text());
    }
}
