using Xunit;

namespace Angelia.NET.IntegrationTests.Features;

public sealed class RestartTests
{
    [Fact]
    public async Task Messages_are_still_there_after_the_host_restarts()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = cts.Token;
        await using var database = await TestDatabase.CreateAsync();
        long id;

        await using (var first = new AngeliaFactory(database.ConnectionString))
        {
            await using var client = await first.ConnectAsync(ct);
            id = await client.PostAsync("restart", "cloud", "before the restart", ct);
        }

        await using var second = new AngeliaFactory(database.ConnectionString);
        await using var again = await second.ConnectAsync(ct);
        var messages = await again.ReadAsync("restart", 0, null, ct);

        var message = Assert.Single(messages);
        Assert.Equal(id, message.GetProperty("id").GetInt64());
        Assert.Equal("before the restart", message.GetProperty("body").GetString());
        Assert.True(await again.PostAsync("restart", "local", "after", ct) > id);
    }

    [Fact]
    public async Task Direct_messages_and_cursors_are_still_there_after_the_host_restarts()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = cts.Token;
        await using var database = await TestDatabase.CreateAsync();
        long acked;
        long pending;

        await using (var first = new AngeliaFactory(database.ConnectionString))
        {
            await using var client = await first.ConnectAsync(ct);
            acked = await client.SendAsync("restart", "cloud", "handled before the restart", ct);
            pending = await client.SendAsync("restart", "cloud", "not handled yet", ct);
            await client.AckAsync("restart", acked, ct);
        }

        await using var second = new AngeliaFactory(database.ConnectionString);
        await using var again = await second.ConnectAsync(ct);
        var (messages, newestId) = await again.InboxAsync("restart", ct);

        Assert.Equal([pending], messages.Ids());
        Assert.Equal(pending, newestId);
        // An ack of 0 moves nothing and returns the cursor as it was before the restart.
        Assert.Equal(acked, await again.AckAsync("restart", 0, ct));
    }
}
