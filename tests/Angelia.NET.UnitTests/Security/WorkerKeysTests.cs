using System.Security.Cryptography;
using System.Text;
using Angelia.NET.Mcp;
using Angelia.NET.Security;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Angelia.NET.UnitTests.Security;

public sealed class WorkerKeysTests
{
    private const string Key = "a-long-random-key";

    private static readonly string KeyHash = HashOf(Key);

    [Fact]
    public void Finds_the_machine_of_exactly_the_configured_key()
    {
        var keys = Access([.. Entry(0, "one", KeyHash), .. Entry(1, "two", HashOf("other").ToUpperInvariant())]).WorkerKeys;

        Assert.Equal(["one", "two"], keys.Machines);
        Assert.Equal("one", keys.Find(Key));
        Assert.Equal("two", keys.Find("other"));
        Assert.Null(keys.Find(Key + "x"));
        Assert.Null(keys.Find(KeyHash));
        Assert.Null(keys.Find(""));
        Assert.Null(Access().WorkerKeys.Find(Key));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("zz55555555555555555555555555555555555555555555555555555555555555")]
    public void Refuses_an_entry_without_a_valid_hash_and_does_not_repeat_the_value(string? hash)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Access(Entry(3, "one", hash)));

        Assert.Contains("Angelia__Workers__3__Sha256", error.Message, StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(hash))
        {
            Assert.DoesNotContain(hash, error.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a machine")]
    [InlineData("-one")]
    [InlineData("a/b")]
    [InlineData("one\n")]
    [InlineData("12345678901234567890123456789012345678901234567890123456789012345")]
    public void Refuses_an_entry_without_a_valid_machine_name(string? name)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Access(Entry(0, name, KeyHash)));

        Assert.Contains("Angelia__Workers__0__Name", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Refuses_a_machine_or_a_hash_that_is_listed_twice()
    {
        var machine = Assert.Throws<InvalidOperationException>(() => Access([.. Entry(0, "one", KeyHash), .. Entry(1, "One", HashOf("other"))]));
        var hash = Assert.Throws<InvalidOperationException>(() => Access([.. Entry(0, "one", KeyHash), .. Entry(1, "two", KeyHash.ToUpperInvariant())]));

        Assert.Contains("The machine in Angelia__Workers__1__Name is listed twice", machine.Message, StringComparison.Ordinal);
        Assert.Contains("The hash in Angelia__Workers__1__Sha256 is listed twice", hash.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Refuses_a_key_that_is_also_the_shared_secret_or_an_inbox_key()
    {
        var secret = Assert.Throws<InvalidOperationException>(() => Access(Entry(0, "one", HashOf("the-shared-secret"))));
        var inbox = Assert.Throws<InvalidOperationException>(() => Access(
        [
            .. Entry(0, "one", KeyHash),
            new("Angelia:InboxKeys:0:Sha256", KeyHash), new("Angelia:InboxKeys:0:Subject", "user-a"), new("Angelia:InboxKeys:0:Name", "one"),
        ]));

        Assert.Contains("hash of the shared secret or of an inbox key", secret.Message, StringComparison.Ordinal);
        Assert.Contains("hash of the shared secret or of an inbox key", inbox.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Refuses_a_single_value_where_the_list_belongs()
    {
        Assert.Contains("must be a list", Assert.Throws<InvalidOperationException>(() => Access(new KeyValuePair<string, string?>("Angelia:Workers", KeyHash))).Message, StringComparison.Ordinal);
        Assert.Contains("must be a list", Assert.Throws<InvalidOperationException>(() => Access(new KeyValuePair<string, string?>("Angelia:Spawn:AllowedClients", "hub"))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_worker_key_is_no_caller_of_a_tool() =>
        Assert.Throws<InvalidOperationException>(() => ToolCaller.From(WorkerKeyIdentity.PrincipalFor("one")));

    [Fact]
    public void Only_a_listed_client_may_start_sessions()
    {
        var clients = Access(new KeyValuePair<string, string?>("Angelia:Spawn:AllowedClients:0", " hub ")).SpawnClients;

        Assert.True(clients.Allows("hub"));
        Assert.False(clients.Allows("HUB"));
        Assert.False(clients.Allows(""));
        Assert.False(clients.Allows(null));
        Assert.False(Access().SpawnClients.Allows("hub"));
        Assert.Throws<InvalidOperationException>(() => Access(new KeyValuePair<string, string?>("Angelia:Spawn:AllowedClients:0", " ")));
    }

    private static string HashOf(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private static KeyValuePair<string, string?>[] Entry(int index, string? name, string? hash) =>
        [new($"Angelia:Workers:{index}:Name", name), new($"Angelia:Workers:{index}:Sha256", hash)];

    private static AccessSettings Access(params KeyValuePair<string, string?>[] settings) =>
        AccessSettings.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection([new(SharedSecret.ConfigurationKey, "the-shared-secret"), .. settings]).Build());
}
