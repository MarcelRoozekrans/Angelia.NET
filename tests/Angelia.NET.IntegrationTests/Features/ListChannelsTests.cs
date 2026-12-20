using System.Text.Json;
using ModelContextProtocol.Client;
using Xunit;

namespace Angelia.NET.IntegrationTests.Features;

/// <summary>Each test runs on a database of its own, so "empty" and the order are exact.</summary>
public sealed class ListChannelsTests
{
    [Fact]
    public async Task An_empty_store_returns_an_empty_list()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var database = await TestDatabase.CreateAsync();
        await using var factory = new AngeliaFactory(database.ConnectionString);
        await using var client = await factory.ConnectAsync(cts.Token);

        var channels = await ListAsync(client, cts.Token);

        Assert.Empty(channels);
    }

    [Fact]
    public async Task Returns_each_channel_with_its_last_id_and_count_newest_activity_first()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var database = await TestDatabase.CreateAsync();
        await using var factory = new AngeliaFactory(database.ConnectionString);
        await using var client = await factory.ConnectAsync(cts.Token);
        await client.PostAsync("alpha", "cloud", "1", cts.Token);
        await client.PostAsync("beta", "local", "2", cts.Token);
        var alphaLast = await client.PostAsync("alpha", "cloud", "3", cts.Token);
        await client.PostAsync("gamma", "local", "4", cts.Token);
        await client.PostAsync("beta", "local", "5", cts.Token);
        var betaLast = await client.PostAsync("beta", "cloud", "6", cts.Token);
        var gammaLast = await client.PostAsync("gamma", "cloud", "7", cts.Token);

        var channels = await ListAsync(client, cts.Token);

        Assert.Equal(["gamma", "beta", "alpha"], channels.Select(c => c.GetProperty("channel").GetString()).ToList());
        Assert.Equal([gammaLast, betaLast, alphaLast], channels.Select(c => c.GetProperty("last_id").GetInt64()));
        Assert.Equal([2, 3, 2], channels.Select(c => c.GetProperty("count").GetInt64()));
    }

    private static async Task<IReadOnlyList<JsonElement>> ListAsync(McpClient client, CancellationToken ct)
    {
        var json = await client.CallJsonAsync("list_channels", new(StringComparer.Ordinal), ct);
        return [.. json.GetProperty("channels").EnumerateArray()];
    }
}
