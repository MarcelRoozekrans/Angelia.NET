using Xunit;

namespace Angelia.NET.IntegrationTests.Features.DirectMessages;

public sealed class DirectMessageSubjectTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    private static string NewInbox() => "inbox-" + Guid.NewGuid().ToString("N");

    private static string NewSubject() => "user-" + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task A_message_sent_with_a_token_reaches_its_subject_only()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        var a = NewSubject();
        var inbox = NewInbox();
        await using var tokenA = await factory.ConnectAsync("/mcp", factory.Identity.CreateToken(a), ct);
        await using var otherTokenA = await factory.ConnectAsync("/mcp", factory.Identity.CreateToken(a), ct);
        await using var tokenB = await factory.ConnectAsync("/mcp", factory.Identity.CreateToken(NewSubject()), ct);
        await using var secret = await factory.ConnectAsync(ct);

        var id = await tokenA.SendAsync(inbox, "claude-ai", "hello", ct);

        Assert.Equal([id], (await otherTokenA.InboxAsync(inbox, ct)).Messages.Ids());
        Assert.Equal([id], (await secret.InboxAsync(inbox, ct, subject: a)).Messages.Ids());
        Assert.Empty((await tokenB.InboxAsync(inbox, ct)).Messages);
        Assert.Equal(0, (await tokenB.InboxAsync(inbox, ct)).NewestId);
        Assert.Empty((await secret.InboxAsync(inbox, ct)).Messages);
        Assert.Empty((await secret.InboxAsync(inbox, ct, subject: NewSubject())).Messages);
    }

    [Fact]
    public async Task A_secret_caller_acts_on_the_named_subjects_inbox_and_without_subject_on_the_secret_scope()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        var a = NewSubject();
        var inbox = NewInbox();
        await using var tokenA = await factory.ConnectAsync("/mcp", factory.Identity.CreateToken(a), ct);
        await using var secret = await factory.ConnectAsync(ct);

        var forA = await secret.SendAsync(inbox, "hook", "for a", ct, subject: a);
        var forSecretScope = await secret.SendAsync(inbox, "script", "for the secret scope", ct);
        var cursor = await secret.AckAsync(inbox, forA, ct, subject: a);

        Assert.Equal(forA, cursor);
        Assert.Empty((await tokenA.InboxAsync(inbox, ct)).Messages);
        Assert.Equal(forA, (await tokenA.InboxAsync(inbox, ct)).NewestId);
        Assert.Equal([forSecretScope], (await secret.InboxAsync(inbox, ct)).Messages.Ids());
    }

    [Theory]
    [InlineData("send")]
    [InlineData("inbox")]
    [InlineData("ack")]
    public async Task A_token_caller_that_passes_subject_gets_a_tool_error(string tool)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        var a = NewSubject();
        var inbox = NewInbox();
        await using var secret = await factory.ConnectAsync(ct);
        await secret.SendAsync(inbox, "hook", "for someone else", ct, subject: NewSubject());
        await using var token = await factory.ConnectAsync("/mcp", factory.Identity.CreateToken(a), ct);

        var result = await token.CallAsync(tool, Arguments(tool, inbox, a), ct);

        Assert.True(result.IsError);
        Assert.Equal("'subject' is only allowed with the shared secret; a call with an access token uses its own subject.", result.Text());
    }

    [Theory]
    [InlineData("send")]
    [InlineData("inbox")]
    [InlineData("ack")]
    public async Task A_token_caller_that_passes_a_null_subject_gets_a_tool_error_too(string tool)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        await using var token = await factory.ConnectAsync("/mcp", factory.Identity.CreateToken(NewSubject()), ct);
        var arguments = Arguments(tool, NewInbox(), subject: null);
        arguments["subject"] = null;

        var result = await token.CallAsync(tool, arguments, ct);

        Assert.True(result.IsError);
        Assert.Equal("'subject' is only allowed with the shared secret; a call with an access token uses its own subject.", result.Text());
    }

    [Theory]
    [InlineData("send")]
    [InlineData("inbox")]
    [InlineData("ack")]
    public async Task A_token_without_a_subject_has_no_inbox(string tool)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        var claims = TestIdentityProvider.ValidClaims();
        claims.Remove("sub");
        await using var token = await factory.ConnectAsync("/mcp", factory.Identity.CreateToken(claims), ct);

        var result = await token.CallAsync(tool, Arguments(tool, NewInbox(), subject: null), ct);

        Assert.True(result.IsError);
        Assert.Equal("The access token has no 'sub' claim, so it has no inbox.", result.Text());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task A_secret_caller_with_a_blank_subject_gets_a_tool_error(string subject)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var secret = await factory.ConnectAsync(cts.Token);

        var result = await secret.CallAsync("inbox", Arguments("inbox", NewInbox(), subject), cts.Token);

        Assert.True(result.IsError);
        Assert.Equal("'subject' must not be empty.", result.Text());
    }

    private static Dictionary<string, object?> Arguments(string tool, string inbox, string? subject)
    {
        var arguments = tool switch
        {
            "send" => new Dictionary<string, object?>(StringComparer.Ordinal) { ["to"] = inbox, ["from"] = "s", ["body"] = "b" },
            "ack" => new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = inbox, ["up_to_id"] = long.MaxValue },
            _ => new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = inbox },
        };
        if (subject is not null)
        {
            arguments["subject"] = subject;
        }

        return arguments;
    }
}
