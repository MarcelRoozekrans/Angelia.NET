using Npgsql;
using Xunit;

namespace Angelia.NET.IntegrationTests.Features;

public sealed class SenderSubTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    [Fact]
    public async Task A_post_made_with_a_token_stores_its_subject_and_one_made_with_the_secret_stores_null()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        var channel = "sub-" + Guid.NewGuid().ToString("N");
        var subject = "user-" + Guid.NewGuid().ToString("N");

        await using var withToken = await factory.ConnectAsync("/mcp", factory.Identity.CreateToken(subject), ct);
        await using var withSecret = await factory.ConnectAsync(ct);
        var byToken = await withToken.PostAsync(channel, "token-session", "from a token", ct);
        var bySecret = await withSecret.PostAsync(channel, "secret-session", "from the secret", ct);

        Assert.Equal(subject, await SenderSubAsync(byToken, ct));
        Assert.Null(await SenderSubAsync(bySecret, ct));
    }

    [Fact]
    public async Task The_tool_output_does_not_show_the_subject()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        var channel = "sub-" + Guid.NewGuid().ToString("N");

        await using var client = await factory.ConnectAsync("/mcp", factory.Identity.CreateToken("hidden-subject"), ct);
        var posted = await client.CallJsonAsync(
            "post", new(StringComparer.Ordinal) { ["channel"] = channel, ["from"] = "s", ["body"] = "b" }, ct);
        var read = await client.CallJsonAsync("read", new(StringComparer.Ordinal) { ["channel"] = channel }, ct);

        Assert.Equal(["id"], posted.EnumerateObject().Select(p => p.Name).ToList(), StringComparer.Ordinal);
        Assert.DoesNotContain("hidden-subject", read.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(
            ["at", "body", "channel", "from", "id"],
            read.GetProperty("messages")[0].EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToList(),
            StringComparer.Ordinal);
    }

    private async Task<string?> SenderSubAsync(long id, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("SELECT sender_sub FROM messages WHERE id = @id", connection);
        command.Parameters.AddWithValue("id", id);
        var value = await command.ExecuteScalarAsync(ct);
        return value is DBNull ? null : (string?)value;
    }
}
