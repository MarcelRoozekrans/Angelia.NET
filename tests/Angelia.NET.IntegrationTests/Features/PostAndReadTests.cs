using Npgsql;
using Xunit;

namespace Angelia.NET.IntegrationTests.Features;

public sealed class PostAndReadTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    private static CancellationToken Timeout() => new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token;

    private static string NewChannel() => "test-" + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task Post_stores_the_message_and_returns_increasing_ids()
    {
        var ct = Timeout();
        await using var client = await factory.ConnectAsync(ct);
        var channel = NewChannel();

        var first = await client.PostAsync(channel, "cloud", "hello", ct);
        var second = await client.PostAsync(NewChannel(), "local", "elsewhere", ct);
        var third = await client.PostAsync(channel, "local", "hi back", ct);

        Assert.True(first > 0);
        Assert.True(second > first);
        Assert.True(third > second);
    }

    [Fact]
    public async Task Read_returns_the_channels_messages_after_after_id_in_id_order()
    {
        var ct = Timeout();
        await using var client = await factory.ConnectAsync(ct);
        var channel = NewChannel();
        var first = await client.PostAsync(channel, "cloud", "one", ct);
        await client.PostAsync(NewChannel(), "other", "not this channel", ct);
        var second = await client.PostAsync(channel, "local", "two", ct);
        var third = await client.PostAsync(channel, "cloud", "three **markdown**", ct);

        var all = await client.ReadAsync(channel, 0, null, ct);
        var afterFirst = await client.ReadAsync(channel, first, null, ct);

        Assert.Equal([first, second, third], all.Select(m => m.GetProperty("id").GetInt64()));
        Assert.Equal([second, third], afterFirst.Select(m => m.GetProperty("id").GetInt64()));
        var message = all[2];
        Assert.Equal(channel, message.GetProperty("channel").GetString());
        Assert.Equal("cloud", message.GetProperty("from").GetString());
        Assert.Equal("three **markdown**", message.GetProperty("body").GetString());
        var at = message.GetProperty("at").GetDateTimeOffset();
        Assert.Equal(TimeSpan.Zero, at.Offset);
        Assert.InRange(at, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(1));
    }

    [Fact]
    public async Task Read_of_an_unknown_channel_or_past_the_last_id_is_empty()
    {
        var ct = Timeout();
        await using var client = await factory.ConnectAsync(ct);
        var channel = NewChannel();
        var id = await client.PostAsync(channel, "cloud", "only", ct);

        Assert.Empty(await client.ReadAsync(NewChannel(), 0, null, ct));
        Assert.Empty(await client.ReadAsync(channel, id, null, ct));
    }

    [Theory]
    [InlineData(null, 50)]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(7, 7)]
    [InlineData(500, 200)]
    public async Task Read_clamps_limit_to_1_to_200_with_a_default_of_50(int? limit, int expected)
    {
        var ct = Timeout();
        var channel = NewChannel();
        await InsertAsync(channel, 205, ct);
        await using var client = await factory.ConnectAsync(ct);

        var messages = await client.ReadAsync(channel, 0, limit, ct);

        Assert.Equal(expected, messages.Count);
    }

    [Theory]
    [InlineData("", "cloud", "body", "channel")]
    [InlineData("   ", "cloud", "body", "channel")]
    [InlineData("channel", "", "body", "from")]
    [InlineData("channel", "cloud", "", "body")]
    public async Task Post_with_an_empty_field_is_a_tool_error_naming_the_argument(string channel, string from, string body, string argument)
    {
        var ct = Timeout();
        await using var client = await factory.ConnectAsync(ct);

        var result = await client.CallAsync("post", new(StringComparer.Ordinal) { ["channel"] = channel, ["from"] = from, ["body"] = body }, ct);

        Assert.True(result.IsError);
        Assert.Equal($"'{argument}' must not be empty.", result.Text());
    }

    [Fact]
    public async Task Post_without_a_required_argument_is_a_tool_error()
    {
        var ct = Timeout();
        await using var client = await factory.ConnectAsync(ct);

        var result = await client.CallAsync("post", new(StringComparer.Ordinal) { ["channel"] = NewChannel(), ["from"] = "cloud" }, ct);

        Assert.True(result.IsError);
        Assert.Contains("body", result.Text(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Read_with_an_argument_of_the_wrong_type_is_a_tool_error()
    {
        var ct = Timeout();
        await using var client = await factory.ConnectAsync(ct);

        var result = await client.CallAsync("read", new(StringComparer.Ordinal) { ["channel"] = NewChannel(), ["after_id"] = "seven" }, ct);

        Assert.True(result.IsError);
        Assert.Contains("after_id", result.Text(), StringComparison.Ordinal);
    }

    private async Task InsertAsync(string channel, int count, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            "INSERT INTO messages (channel, sender, body) SELECT @channel, 'seed', 'n' || g FROM generate_series(1, @count) g",
            connection);
        command.Parameters.AddWithValue("channel", channel);
        command.Parameters.AddWithValue("count", count);
        await command.ExecuteNonQueryAsync(ct);
    }
}
