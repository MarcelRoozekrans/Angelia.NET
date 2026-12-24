using Xunit;

namespace Angelia.NET.IntegrationTests.Features.DirectMessages;

/// <summary>Direct messages stay out of the channel tools. A database of its own, so the channel list is exact.</summary>
public sealed class DirectMessageSeparationTests
{
    [Fact]
    public async Task Direct_messages_do_not_appear_in_read_wait_or_list_channels()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        await using var database = await TestDatabase.CreateAsync();
        await using var factory = new AngeliaFactory(database.ConnectionString);
        await using var client = await factory.ConnectAsync(ct);
        var posted = await client.PostAsync("shared", "cloud", "on a channel", ct);

        await client.SendAsync("shared", "cloud", "direct", ct);
        var read = await client.ReadAsync("shared", 0, null, ct);
        var waited = await client.CallJsonAsync(
            "wait", new(StringComparer.Ordinal) { ["channel"] = "shared", ["after_id"] = posted, ["timeout_seconds"] = 1 }, ct);
        var channels = await client.CallJsonAsync("list_channels", new(StringComparer.Ordinal), ct);

        Assert.Equal([posted], read.Ids());
        Assert.Empty(waited.GetProperty("messages").EnumerateArray());
        var channel = Assert.Single(channels.GetProperty("channels").EnumerateArray());
        Assert.Equal(posted, channel.GetProperty("last_id").GetInt64());
        Assert.Equal(1, channel.GetProperty("count").GetInt64());
    }

    [Fact]
    public async Task Posts_do_not_appear_in_an_inbox_of_the_same_name()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        await using var database = await TestDatabase.CreateAsync();
        await using var factory = new AngeliaFactory(database.ConnectionString);
        await using var client = await factory.ConnectAsync(ct);

        await client.PostAsync("shared", "cloud", "on a channel", ct);
        var (messages, newestId) = await client.InboxAsync("shared", ct);

        Assert.Empty(messages);
        Assert.Equal(0, newestId);
    }
}
