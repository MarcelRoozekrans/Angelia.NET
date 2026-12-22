using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace Angelia.NET.IntegrationTests.Security;

public sealed class AccessTokenTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    private const string MetadataUrl = "https://angelia.test/.well-known/oauth-protected-resource/mcp";
    private const string Challenge = $"resource_metadata=\"{MetadataUrl}\", scope=\"angelia\"";

    [Theory]
    [InlineData("/.well-known/oauth-protected-resource/mcp")]
    [InlineData("/.well-known/oauth-protected-resource")]
    public async Task The_protected_resource_metadata_is_served_without_authentication(string path)
    {
        using var http = factory.CreateClient();

        using var response = await http.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var metadata = JsonNode.Parse(await response.Content.ReadAsStringAsync());
        var expected = JsonNode.Parse("""
            {
              "resource": "https://angelia.test/mcp",
              "authorization_servers": ["https://auth.test/realms/test"],
              "scopes_supported": ["angelia"],
              "bearer_methods_supported": ["header"]
            }
            """);
        Assert.True(JsonNode.DeepEquals(expected, metadata), metadata?.ToJsonString());
    }

    [Fact]
    public async Task A_request_without_credentials_gets_401_with_a_challenge_that_points_to_the_metadata()
    {
        using var http = factory.CreateClient();

        using var response = await http.SendInitializeAsync("/mcp", bearer: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer " + Challenge, WwwAuthenticate(response));
    }

    [Fact]
    public async Task A_valid_token_with_the_audience_and_the_group_can_call_all_four_tools()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;

        await using var client = await factory.ConnectAsync("/mcp", factory.Identity.CreateToken(), ct);
        var id = await client.PostAsync("oauth", "token-session", "hello", ct);
        var messages = await client.ReadAsync("oauth", 0, null, ct);
        var waited = await client.CallJsonAsync("wait", new(StringComparer.Ordinal) { ["channel"] = "oauth", ["after_id"] = 0, ["timeout_seconds"] = 1 }, ct);
        var channels = await client.CallJsonAsync("list_channels", new(StringComparer.Ordinal), ct);

        Assert.Contains(messages, m => m.GetProperty("id").GetInt64() == id);
        Assert.Contains(waited.GetProperty("messages").EnumerateArray(), m => m.GetProperty("id").GetInt64() == id);
        Assert.Contains(channels.GetProperty("channels").EnumerateArray(), c => string.Equals(c.GetProperty("channel").GetString(), "oauth", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_token_that_expired_within_the_clock_skew_is_still_accepted()
    {
        var claims = TestIdentityProvider.ValidClaims();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        claims["nbf"] = now - 120;
        claims["exp"] = now - 10;
        using var http = factory.CreateClient();

        using var response = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken(claims));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    public static TheoryData<string> Rejected => new()
    {
        "a wrong signature",
        "an unknown key",
        "alg none",
        "alg HS256",
        "another issuer",
        "the issuer with a trailing slash",
        "no audience of this resource",
        "the resource with a trailing slash as audience",
        "an expired token",
        "a token not valid yet",
        "no exp",
        "not a JWT",
    };

    [Theory]
    [MemberData(nameof(Rejected))]
    public async Task A_token_that_fails_validation_gets_401_invalid_token(string flaw)
    {
        using var http = factory.CreateClient();

        using var response = await http.SendInitializeAsync("/mcp", Token(flaw));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer error=\"invalid_token\", " + Challenge, WwwAuthenticate(response));
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task A_valid_token_without_the_required_group_gets_403_insufficient_scope()
    {
        var claims = TestIdentityProvider.ValidClaims();
        claims["groups"] = new JsonArray("other", "angelia-users-extra", "/angelia-users");
        using var http = factory.CreateClient();

        using var response = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken(claims));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("Bearer error=\"insufficient_scope\", " + Challenge, WwwAuthenticate(response));
    }

    [Fact]
    public async Task A_token_without_a_groups_claim_gets_403()
    {
        var claims = TestIdentityProvider.ValidClaims();
        claims.Remove("groups");
        using var http = factory.CreateClient();

        using var response = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken(claims));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Tokens_never_reach_the_log_a_trace_or_a_response()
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
            .UseSetting("Logging:LogLevel:Microsoft", "Trace")
            .UseSetting("Logging:LogLevel:Microsoft.AspNetCore", "Trace"));
        using var http = verbose.CreateClient();
        var noGroup = TestIdentityProvider.ValidClaims();
        noGroup.Remove("groups");
        var tokens = new[]
        {
            factory.Identity.CreateToken(),
            Token("an expired token"),
            Token("a wrong signature"),
            Token("not a JWT"),
            factory.Identity.CreateToken(noGroup),
        };

        var bodies = new List<string>();
        foreach (var token in tokens)
        {
            using var response = await http.SendInitializeAsync("/mcp", token);
            bodies.Add(await response.Content.ReadAsStringAsync() + response.Headers);
        }

        Assert.Contains(factory.Logs, l => l.Message.StartsWith("Rejected an access token: ", StringComparison.Ordinal));
        foreach (var token in tokens)
        {
            // The signature, or for the malformed token the whole value, is what must never leak.
            var part = token.Contains('.', StringComparison.Ordinal) ? token[(token.LastIndexOf('.') + 1)..] : token;
            Assert.DoesNotContain(factory.Logs, l => l.Message.Contains(part, StringComparison.Ordinal) || l.Exception?.ToString().Contains(part, StringComparison.Ordinal) == true);
            Assert.DoesNotContain(bodies, b => b.Contains(part, StringComparison.Ordinal));
            lock (spans)
            {
                Assert.DoesNotContain(spans, s =>
                    s.DisplayName.Contains(part, StringComparison.Ordinal) ||
                    s.TagObjects.Any(t => t.Value?.ToString()?.Contains(part, StringComparison.Ordinal) == true));
            }
        }
    }

    private string Token(string flaw)
    {
        var identity = factory.Identity;
        var claims = TestIdentityProvider.ValidClaims();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        switch (flaw)
        {
            case "a wrong signature":
                {
                    using var other = RSA.Create(2048);
                    return TestIdentityProvider.Sign(claims, identity.Current.Kid, other);
                }

            case "an unknown key":
                {
                    using var other = RSA.Create(2048);
                    return TestIdentityProvider.Sign(claims, "unknown-kid", other);
                }

            case "alg none":
                return identity.CreateUnsignedToken();
            case "alg HS256":
                return identity.CreateHmacToken();
            case "another issuer":
                claims["iss"] = "https://auth.test/realms/other";
                break;
            case "the issuer with a trailing slash":
                claims["iss"] = TestIdentityProvider.Authority + "/";
                break;
            case "no audience of this resource":
                claims["aud"] = new JsonArray("account", "https://other.test/mcp");
                break;
            case "the resource with a trailing slash as audience":
                claims["aud"] = TestIdentityProvider.Resource + "/";
                break;
            case "an expired token":
                claims["exp"] = now - 60;
                break;
            case "a token not valid yet":
                claims["nbf"] = now + 60;
                break;
            case "no exp":
                claims.Remove("exp");
                break;
            case "not a JWT":
                return "not-a-jwt-" + Guid.NewGuid().ToString("N");
            default:
                throw new ArgumentOutOfRangeException(nameof(flaw), flaw, "Unknown flaw.");
        }

        return identity.CreateToken(claims);
    }

    private static string WwwAuthenticate(HttpResponseMessage response) =>
        string.Join(", ", response.Headers.NonValidated["WWW-Authenticate"]);
}
