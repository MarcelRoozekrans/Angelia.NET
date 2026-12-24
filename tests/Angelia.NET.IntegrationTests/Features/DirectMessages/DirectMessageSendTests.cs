using Angelia.NET.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Angelia.NET.IntegrationTests.Features.DirectMessages;

public sealed class DirectMessageSendTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    private static string NewInbox() => "inbox-" + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task Send_stores_the_message_for_the_inbox_and_returns_its_id()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        await using var client = await factory.ConnectAsync(ct);
        var inbox = NewInbox();

        var first = await client.SendAsync(inbox, "cloud", "one", ct);
        var second = await client.SendAsync(inbox, "local", "two", ct);
        await client.SendAsync(NewInbox(), "cloud", "for another inbox", ct);
        var (messages, newestId) = await client.InboxAsync(inbox, ct);

        Assert.True(second > first);
        Assert.Equal([first, second], messages.Ids());
        Assert.Equal(second, newestId);
        Assert.Equal("cloud", messages[0].GetProperty("from").GetString());
        Assert.Equal("one", messages[0].GetProperty("body").GetString());
        Assert.Equal(
            ["at", "body", "from", "id"],
            messages[0].EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToList(),
            StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("to")]
    [InlineData("from")]
    [InlineData("body")]
    public async Task Send_with_a_blank_argument_is_a_tool_error(string blank)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client = await factory.ConnectAsync(cts.Token);
        var arguments = new Dictionary<string, object?>(StringComparer.Ordinal) { ["to"] = NewInbox(), ["from"] = "cloud", ["body"] = "hi" };
        arguments[blank] = " ";

        var result = await client.CallAsync("send", arguments, cts.Token);

        Assert.True(result.IsError);
        Assert.Equal($"'{blank}' must not be empty.", result.Text());
    }

    [Fact]
    public async Task A_send_inserts_only_while_it_holds_the_send_gate()
    {
        // Sends take turns, so they commit in id order: an ack up to an id that committed before a
        // lower one would hide the lower one for good.
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        await using var client = await factory.ConnectAsync(ct);
        var inbox = NewInbox();
        var gate = factory.Services.GetRequiredService<SendGate>();

        Task<long> send;
        using (await gate.EnterAsync(ct))
        {
            send = client.SendAsync(inbox, "cloud", "waits for the gate", ct);

            // Wait until the send has reached the gate, so the checks below test the gate itself.
            while (gate.Entering == 0 && !send.IsCompleted)
            {
                await Task.Delay(10, ct);
            }

            Assert.False(send.IsCompleted);
            Assert.Empty((await client.InboxAsync(inbox, ct)).Messages);
        }

        var id = await send;
        Assert.Equal([id], (await client.InboxAsync(inbox, ct)).Messages.Ids());
    }

    [Fact]
    public async Task A_send_made_with_a_token_stores_its_subject_as_the_sender_and_the_recipient()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        var subject = "user-" + Guid.NewGuid().ToString("N");
        await using var withToken = await factory.ConnectAsync("/mcp", factory.Identity.CreateToken(subject), ct);
        await using var withSecret = await factory.ConnectAsync(ct);

        var byToken = await withToken.SendAsync(NewInbox(), "token-session", "from a token", ct);
        var bySecret = await withSecret.SendAsync(NewInbox(), "secret-session", "from the secret", ct);
        var bySecretForSubject = await withSecret.SendAsync(NewInbox(), "hook", "for the subject", ct, subject: subject);

        Assert.Equal((subject, subject), await SubjectsAsync(byToken, ct));
        Assert.Equal((null, null), await SubjectsAsync(bySecret, ct));
        Assert.Equal((null, subject), await SubjectsAsync(bySecretForSubject, ct));
    }

    private async Task<(string? Sender, string? Recipient)> SubjectsAsync(long id, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("SELECT sender_sub, recipient_sub FROM direct_messages WHERE id = @id", connection);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        Assert.True(await reader.ReadAsync(ct));
        return (reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1));
    }
}
