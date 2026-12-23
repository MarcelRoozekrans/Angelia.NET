using Xunit;

namespace Angelia.NET.IntegrationTests.Features.DirectMessages;

public sealed class DirectMessageAckTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    private static string NewInbox() => "inbox-" + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task After_an_ack_the_inbox_no_longer_returns_messages_up_to_the_cursor()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        await using var client = await factory.ConnectAsync(ct);
        var inbox = NewInbox();
        var first = await client.SendAsync(inbox, "cloud", "one", ct);
        var second = await client.SendAsync(inbox, "cloud", "two", ct);
        var third = await client.SendAsync(inbox, "cloud", "three", ct);

        var cursor = await client.AckAsync(inbox, second, ct);
        var (messages, newestId) = await client.InboxAsync(inbox, ct);

        Assert.True(first < cursor);
        Assert.Equal(second, cursor);
        Assert.Equal([third], messages.Ids());
        Assert.Equal(third, newestId);
    }

    [Fact]
    public async Task An_ack_with_an_older_id_leaves_the_cursor_where_it_is()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        await using var client = await factory.ConnectAsync(ct);
        var inbox = NewInbox();
        var first = await client.SendAsync(inbox, "cloud", "one", ct);
        var second = await client.SendAsync(inbox, "cloud", "two", ct);
        await client.AckAsync(inbox, second, ct);

        var older = await client.AckAsync(inbox, first, ct);
        var negative = await client.AckAsync(inbox, -1, ct);
        var (messages, _) = await client.InboxAsync(inbox, ct);

        Assert.Equal(second, older);
        Assert.Equal(second, negative);
        Assert.Empty(messages);
    }

    [Fact]
    public async Task An_ack_above_the_newest_message_moves_the_cursor_only_to_it_so_a_later_message_is_returned()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        await using var client = await factory.ConnectAsync(ct);
        var inbox = NewInbox();
        var sent = await client.SendAsync(inbox, "cloud", "one", ct);

        var cursor = await client.AckAsync(inbox, long.MaxValue, ct);
        var later = await client.SendAsync(inbox, "cloud", "after the ack", ct);
        var (messages, newestId) = await client.InboxAsync(inbox, ct);

        Assert.Equal(sent, cursor);
        Assert.Equal([later], messages.Ids());
        Assert.Equal(later, newestId);
    }

    [Fact]
    public async Task An_ack_on_an_empty_inbox_does_not_hide_a_message_sent_afterwards()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        await using var client = await factory.ConnectAsync(ct);
        var inbox = NewInbox();
        await client.SendAsync(NewInbox(), "cloud", "raises the id in another inbox", ct);

        var cursor = await client.AckAsync(inbox, long.MaxValue, ct);
        var later = await client.SendAsync(inbox, "cloud", "after the ack", ct);
        var (messages, _) = await client.InboxAsync(inbox, ct);

        Assert.Equal(0, cursor);
        Assert.Equal([later], messages.Ids());
    }

    [Fact]
    public async Task An_ack_moves_only_the_cursor_of_its_own_inbox()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        await using var client = await factory.ConnectAsync(ct);
        var inbox = NewInbox();
        var other = NewInbox();
        await client.SendAsync(inbox, "cloud", "mine", ct);
        var theirs = await client.SendAsync(other, "cloud", "theirs", ct);

        await client.AckAsync(inbox, long.MaxValue, ct);
        var (messages, _) = await client.InboxAsync(other, ct);

        Assert.Equal([theirs], messages.Ids());
    }

    [Fact]
    public async Task Ack_without_up_to_id_or_with_a_blank_name_is_a_tool_error()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client = await factory.ConnectAsync(cts.Token);

        var missing = await client.CallAsync("ack", new(StringComparer.Ordinal) { ["name"] = NewInbox() }, cts.Token);
        var blank = await client.CallAsync("ack", new(StringComparer.Ordinal) { ["name"] = " ", ["up_to_id"] = 1 }, cts.Token);

        Assert.True(missing.IsError);
        Assert.Equal("'up_to_id' is required.", missing.Text());
        Assert.True(blank.IsError);
        Assert.Equal("'name' must not be empty.", blank.Text());
    }
}
