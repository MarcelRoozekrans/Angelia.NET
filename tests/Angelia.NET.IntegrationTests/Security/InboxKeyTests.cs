using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Angelia.NET.Mcp;
using Angelia.NET.Security;
using Microsoft.AspNetCore.Hosting;
using Npgsql;
using Xunit;

namespace Angelia.NET.IntegrationTests.Security;

public sealed class InboxKeyTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    [Fact]
    public async Task A_key_reads_its_inbox_with_the_same_result_as_a_token_for_its_subject()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        await using var token = await factory.ConnectAsync("/mcp", factory.Identity.CreateToken(factory.KeySubject), ct);
        await using var key = await factory.ConnectAsync("/mcp", factory.InboxKey, ct);
        await using var next = await factory.ConnectAsync("/mcp", factory.NextInboxKey, ct);
        var id = await token.SendAsync(factory.KeyInbox, "claude-ai", "hello", ct);

        var expected = (await token.CallAsync("inbox", Inbox(factory.KeyInbox), ct)).Text();
        var plain = await key.CallAsync("inbox", Inbox(factory.KeyInbox), ct);
        var withSubject = await key.CallAsync("inbox", Inbox(factory.KeyInbox, factory.KeySubject), ct);
        var withNextKey = await next.CallAsync("inbox", Inbox(factory.KeyInbox), ct);

        Assert.Contains($"\"id\":{id.ToString(CultureInfo.InvariantCulture)}", expected, StringComparison.Ordinal);
        Assert.All([plain, withSubject, withNextKey], result =>
        {
            Assert.NotEqual(true, result.IsError);
            Assert.Equal(expected, result.Text());
        });
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task A_key_gets_a_tool_error_and_no_messages_for_another_inbox(bool otherName, bool otherSubject)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        var name = otherName ? factory.KeyInbox + "x" : factory.KeyInbox;
        var subject = otherSubject ? factory.KeySubject + "x" : factory.KeySubject;
        await using var secret = await factory.ConnectAsync(ct);
        await secret.SendAsync(name, "hook", "not for the key", ct, subject);
        await using var key = await factory.ConnectAsync("/mcp", factory.InboxKey, ct);

        var result = await key.CallAsync("inbox", Inbox(name, subject), ct);

        Assert.True(result.IsError);
        Assert.DoesNotContain("not for the key", result.Text(), StringComparison.Ordinal);
        Assert.Contains("this inbox key is for", result.Text(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_key_never_reads_the_inbox_of_the_secret_scope()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        await using var secret = await factory.ConnectAsync(ct);
        await secret.SendAsync(factory.KeyInbox, "script", "for the secret scope", ct);
        await using var key = await factory.ConnectAsync("/mcp", factory.InboxKey, ct);
        var nullSubject = Inbox(factory.KeyInbox);
        nullSubject["subject"] = null;

        var absent = await key.CallAsync("inbox", Inbox(factory.KeyInbox), ct);
        var explicitNull = await key.CallAsync("inbox", nullSubject, ct);
        var blank = await key.CallAsync("inbox", Inbox(factory.KeyInbox, " "), ct);

        Assert.DoesNotContain("for the secret scope", absent.Text(), StringComparison.Ordinal);
        Assert.DoesNotContain("for the secret scope", explicitNull.Text(), StringComparison.Ordinal);
        Assert.True(blank.IsError);
    }

    [Fact]
    public async Task Every_tool_except_inbox_refuses_a_key_and_changes_nothing()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = cts.Token;
        await using var secret = await factory.ConnectAsync(ct);
        await using var key = await factory.ConnectAsync("/mcp", factory.InboxKey, ct);
        await secret.SendAsync(factory.KeyInbox, "hook", "to acknowledge", ct, factory.KeySubject);
        var tools = (await key.ListToolsAsync(cancellationToken: ct))
            .Where(t => !string.Equals(t.Name, "inbox", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(tools);
        var before = await SnapshotAsync(ct);

        foreach (var tool in tools)
        {
            var result = await key.CallAsync(tool.Name, ValidArguments(tool.JsonSchema), ct);

            Assert.True(result.IsError, tool.Name);
            Assert.Equal($"An inbox key cannot call '{tool.Name}'; it can only read its own inbox.", result.Text());
        }

        Assert.Equal(before, await SnapshotAsync(ct), StringComparer.Ordinal);

        // The same arguments work with the secret and do change something, so the key was refused
        // for being a key and the snapshot sees a change. The tools for sessions refuse the secret
        // too; SpawnClientsTests covers those.
        var hubTools = McpTools.All.Where(t => t.SpawnClientsOnly).Select(t => t.Definition.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var tool in tools.Where(t => !hubTools.Contains(t.Name)))
        {
            var result = await secret.CallAsync(tool.Name, ValidArguments(tool.JsonSchema), ct);

            Assert.False(result.IsError == true, $"{tool.Name}: {result.Text()}");
        }

        Assert.NotEqual(before, await SnapshotAsync(ct), StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_key_that_is_not_configured_gets_the_same_401_as_any_invalid_credential()
    {
        using var http = factory.CreateClient();

        using var unknown = await http.SendInitializeAsync("/mcp", factory.InboxKey + "x");
        using var hash = await http.SendInitializeAsync("/mcp", Hash(factory.InboxKey));
        using var invalid = await http.SendInitializeAsync("/mcp", "wrong");

        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, hash.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        Assert.Equal(invalid.Headers.NonValidated["WWW-Authenticate"].ToString(), unknown.Headers.NonValidated["WWW-Authenticate"].ToString());
        Assert.Equal(await invalid.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_key_works_next_to_only_oauth_or_only_the_secret(bool oauth)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var host = factory.WithWebHostBuilder(b =>
        {
            if (oauth)
            {
                b.UseSetting(SharedSecret.ConfigurationKey, "");
            }
            else
            {
                b.UseSetting(OAuthOptions.AuthorityKey, "").UseSetting(OAuthOptions.ResourceKey, "").UseSetting(OAuthOptions.RequiredGroupKey, "");
            }
        });
        using var http = host.CreateClient();

        using var key = await http.SendInitializeAsync("/mcp", factory.InboxKey);
        using var unknown = await http.SendInitializeAsync("/mcp", factory.InboxKey + "x");

        Assert.Equal(HttpStatusCode.OK, key.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
    }

    [Fact]
    public void The_host_refuses_to_start_with_only_inbox_keys()
    {
        using var keysOnly = factory.WithWebHostBuilder(b => b
            .UseSetting(SharedSecret.ConfigurationKey, "")
            .UseSetting(OAuthOptions.AuthorityKey, "")
            .UseSetting(OAuthOptions.ResourceKey, "")
            .UseSetting(OAuthOptions.RequiredGroupKey, ""));

        var error = Assert.Throws<InvalidOperationException>(() => keysOnly.CreateClient());

        Assert.Contains("Neither OAuth nor a shared secret is configured", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Sha256", "not-a-hash")]
    [InlineData("Sha256", "")]
    [InlineData("Subject", "")]
    [InlineData("Name", "")]
    public void The_host_refuses_to_start_with_an_incomplete_or_invalid_entry(string setting, string value)
    {
        using var broken = factory.WithWebHostBuilder(b => b.UseSetting($"{InboxKeys.ConfigurationKey}:1:{setting}", value));

        var error = Assert.Throws<InvalidOperationException>(() => broken.CreateClient());

        Assert.Contains($"Angelia__InboxKeys__1__{setting}", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_host_refuses_to_start_with_a_hash_listed_twice_or_with_the_secret_as_a_key()
    {
        using var twice = factory.WithWebHostBuilder(b => b.UseSetting($"{InboxKeys.ConfigurationKey}:1:Sha256", Hash(factory.InboxKey)));
        using var secret = factory.WithWebHostBuilder(b => b.UseSetting($"{InboxKeys.ConfigurationKey}:1:Sha256", Hash(factory.Secret)));

        Assert.Contains("listed twice", Assert.Throws<InvalidOperationException>(() => twice.CreateClient()).Message, StringComparison.Ordinal);
        Assert.Contains("hash of the shared secret", Assert.Throws<InvalidOperationException>(() => secret.CreateClient()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_key_never_reaches_the_log_a_trace_or_an_error_response()
    {
        var spans = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a => { lock (spans) { spans.Add(a); } },
        };
        ActivitySource.AddActivityListener(listener);
        await using var verbose = factory.WithWebHostBuilder(b => b
            .UseSetting("Logging:LogLevel:Default", "Trace")
            .UseSetting("Logging:LogLevel:Microsoft.AspNetCore", "Trace"));
        using var http = verbose.CreateClient();
        var almost = factory.InboxKey[..^1];

        using var accepted = await http.SendInitializeAsync("/mcp", factory.InboxKey);
        using var refusedTool = await http.SendToolCallAsync("list_channels", factory.InboxKey);
        using var byPath = await http.SendInitializeAsync("/mcp/" + factory.InboxKey, factory.InboxKey);
        using var wrong = await http.SendInitializeAsync("/mcp", almost);

        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Contains("An inbox key cannot call", await refusedTool.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, byPath.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        foreach (var response in new[] { accepted, refusedTool, byPath, wrong })
        {
            Assert.DoesNotContain(almost, response.Headers + await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.NotEmpty(factory.Logs);
        Assert.DoesNotContain(factory.Logs, l => (l.Message + l.Exception).Contains(almost, StringComparison.Ordinal));
        lock (spans)
        {
            Assert.Contains(spans, s => string.Equals(s.Source.Name, "Microsoft.AspNetCore", StringComparison.Ordinal));
            Assert.DoesNotContain(spans, s =>
                s.DisplayName.Contains(almost, StringComparison.Ordinal) ||
                s.TagObjects.Any(t => t.Value?.ToString()?.Contains(almost, StringComparison.Ordinal) == true));
        }
    }

    private static string Hash(string key) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)));

    private static Dictionary<string, object?> Inbox(string name, string? subject = null)
    {
        var arguments = new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = name };
        if (subject is not null)
        {
            arguments["subject"] = subject;
        }

        return arguments;
    }

    /// <summary>Every argument of the schema, on the key's own inbox where a tool has one, so only the key is in the way.</summary>
    private Dictionary<string, object?> ValidArguments(JsonElement schema)
    {
        var arguments = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (!schema.TryGetProperty("properties", out var properties))
        {
            return arguments;
        }

        foreach (var property in properties.EnumerateObject())
        {
            arguments[property.Name] = (property.Name, property.Value.GetProperty("type").GetString()) switch
            {
                ("subject", _) => factory.KeySubject,
                ("name" or "to", _) => factory.KeyInbox,
                (_, "integer") => 1,
                (_, "boolean") => true,
                _ => "x",
            };
        }

        return arguments;
    }

    /// <summary>The content of every table, so a tool that writes anywhere shows up.</summary>
    private async Task<string> SnapshotAsync(CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            """
            SELECT string_agg(table_name || ':' || query_to_xml(format('SELECT * FROM %I.%I t ORDER BY t::text', table_schema, table_name), true, false, '')::text, E'\n' ORDER BY table_name)
            FROM information_schema.tables
            WHERE table_schema = 'public' AND table_type = 'BASE TABLE'
            """,
            connection);
        return (string)(await command.ExecuteScalarAsync(ct))!;
    }
}
