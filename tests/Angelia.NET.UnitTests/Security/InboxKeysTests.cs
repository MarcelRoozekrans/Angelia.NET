using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Angelia.NET.Mcp;
using Angelia.NET.Security;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Angelia.NET.UnitTests.Security;

public sealed class InboxKeysTests
{
    private const string Key = "a-long-random-key";

    private static readonly string KeyHash = HashOf(Key);

    [Fact]
    public void No_entries_means_no_keys()
    {
        var access = Access(Secret());

        Assert.Null(access.InboxKeys.Find(Key));
        Assert.Null(access.InboxKeys.Find(""));
    }

    [Fact]
    public void Finds_the_entry_of_exactly_the_configured_key()
    {
        var keys = Access([.. Secret(), .. Entry(0, KeyHash, "user-a", "one"), .. Entry(1, HashOf("other"), "user-b", "two")]).InboxKeys;

        Assert.Equal(new InboxKey("user-a", "one"), keys.Find(Key));
        Assert.Equal(new InboxKey("user-b", "two"), keys.Find("other"));
        Assert.Null(keys.Find(Key + "x"));
        Assert.Null(keys.Find(Key.ToUpperInvariant()));
        Assert.Null(keys.Find(KeyHash));
        Assert.Null(keys.Find(""));
    }

    [Fact]
    public void An_inbox_can_have_two_keys_and_a_hash_can_be_upper_case()
    {
        var keys = Access([.. Secret(), .. Entry(0, KeyHash.ToUpperInvariant(), "user-a", "one"), .. Entry(1, HashOf("next"), "user-a", "one")]).InboxKeys;

        Assert.Equal(keys.Find(Key), keys.Find("next"));
        Assert.NotNull(keys.Find(Key));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("zz55555555555555555555555555555555555555555555555555555555555555")]
    [InlineData("5555555555555555555555555555555555555555555555555555555555555")]
    [InlineData("55555555555555555555555555555555555555555555555555555555555555555555")]
    public void Refuses_an_entry_without_a_valid_hash_and_does_not_repeat_the_value(string? hash)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Access([.. Secret(), .. Entry(3, hash, "user-a", "one")]));

        Assert.Contains("Angelia__InboxKeys__3__Sha256", error.Message, StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(hash))
        {
            Assert.DoesNotContain(hash, error.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Refuses_an_entry_without_a_subject_or_a_name(string? blank)
    {
        var subject = Assert.Throws<InvalidOperationException>(() => Access([.. Secret(), .. Entry(0, KeyHash, blank, "one")]));
        var name = Assert.Throws<InvalidOperationException>(() => Access([.. Secret(), .. Entry(0, KeyHash, "user-a", blank)]));

        Assert.Contains("Angelia__InboxKeys__0__Subject", subject.Message, StringComparison.Ordinal);
        Assert.Contains("Angelia__InboxKeys__0__Name", name.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Refuses_a_hash_that_is_listed_twice_also_in_another_case()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            Access([.. Secret(), .. Entry(0, KeyHash, "user-a", "one"), .. Entry(1, KeyHash.ToUpperInvariant(), "user-b", "two")]));

        Assert.Contains("listed twice", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Refuses_a_single_value_where_the_list_belongs()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Access([.. Secret(), new("Angelia:InboxKeys", KeyHash)]));

        Assert.Contains("must be a list", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Refuses_a_key_that_is_the_shared_secret()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Access([.. Secret(Key), .. Entry(0, KeyHash, "user-a", "one")]));

        Assert.Contains("hash of the shared secret", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Refuses_inbox_keys_with_neither_oauth_nor_the_secret()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Access(Entry(0, KeyHash, "user-a", "one")));

        Assert.Contains("Neither OAuth nor a shared secret is configured", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_key_is_a_caller_of_its_own_kind()
    {
        var key = new InboxKey("user-a", "one");

        var caller = ToolCaller.From(InboxKeyIdentity.PrincipalFor(key));

        Assert.Equal(key, caller.InboxKey);
        Assert.False(caller.ByToken);
        Assert.NotEqual(default, caller);
    }

    [Fact]
    public void The_claims_of_a_token_cannot_make_it_a_key()
    {
        var token = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "user-a"), new Claim("name", "one")], InboxKeyIdentity.Scheme));

        var caller = ToolCaller.From(token);

        Assert.Null(caller.InboxKey);
        Assert.True(caller.ByToken);
    }

    private static string HashOf(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private static KeyValuePair<string, string?>[] Secret(string value = "the-shared-secret") => [new(SharedSecret.ConfigurationKey, value)];

    private static KeyValuePair<string, string?>[] Entry(int index, string? hash, string? subject, string? name) =>
    [
        new($"Angelia:InboxKeys:{index}:Sha256", hash),
        new($"Angelia:InboxKeys:{index}:Subject", subject),
        new($"Angelia:InboxKeys:{index}:Name", name),
    ];

    private static AccessSettings Access(params KeyValuePair<string, string?>[] settings) =>
        AccessSettings.FromConfiguration(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
}
