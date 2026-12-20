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
}
