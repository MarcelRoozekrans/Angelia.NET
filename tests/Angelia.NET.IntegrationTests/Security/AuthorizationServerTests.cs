using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Security.Cryptography;
using Xunit;

namespace Angelia.NET.IntegrationTests.Security;

/// <summary>
/// How the host deals with the authorization server's keys: the JWKS cache, its refresh on an
/// unknown key and an outage. Each test runs a host of its own, so it starts with an empty cache.
/// </summary>
public sealed class AuthorizationServerTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    [Fact]
    public async Task A_new_signing_key_is_picked_up_without_a_restart()
    {
        var time = new ManualTime();
        await using var host = WithClock(time);
        using var http = host.CreateClient();
        using var before = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());

        factory.Identity.PublishNewKey();
        time.Advance(TimeSpan.FromSeconds(61));
        var fetches = factory.Identity.JwksFetches;
        using var after = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());

        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        Assert.Equal(1, factory.Identity.JwksFetches - fetches);
    }

    [Fact]
    public async Task A_key_rotated_within_a_minute_of_the_last_fetch_waits_for_the_minute_to_pass()
    {
        var time = new ManualTime();
        await using var host = WithClock(time);
        using var http = host.CreateClient();
        using var before = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());

        factory.Identity.PublishNewKey();
        var token = factory.Identity.CreateToken();
        time.Advance(TimeSpan.FromSeconds(30));
        using var tooSoon = await http.SendInitializeAsync("/mcp", token);
        time.Advance(TimeSpan.FromSeconds(31));
        using var after = await http.SendInitializeAsync("/mcp", token);

        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, tooSoon.StatusCode);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
    }

    [Fact]
    public async Task Unknown_keys_fetch_the_jwks_again_at_most_once_a_minute()
    {
        await using var host = factory.WithWebHostBuilder(_ => { });
        using var http = host.CreateClient();
        using var first = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());
        var fetches = factory.Identity.JwksFetches;

        for (var i = 0; i < 5; i++)
        {
            using var stranger = RSA.Create(2048);
            using var refused = await http.SendInitializeAsync(
                "/mcp", TestIdentityProvider.Sign(TestIdentityProvider.ValidClaims(), "unknown-" + i, stranger));
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        }

        using var still = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, still.StatusCode);
        Assert.InRange(factory.Identity.JwksFetches - fetches, 0, 1);
    }

    [Fact]
    public async Task During_an_outage_unknown_keys_try_the_authorization_server_at_most_once_a_minute()
    {
        await using var host = factory.WithWebHostBuilder(_ => { });
        using var http = host.CreateClient();
        using var warm = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());
        factory.Identity.Unreachable = true;
        try
        {
            var requests = factory.Identity.Requests;
            for (var i = 0; i < 5; i++)
            {
                using var stranger = RSA.Create(2048);
                using var refused = await http.SendInitializeAsync(
                    "/mcp", TestIdentityProvider.Sign(TestIdentityProvider.ValidClaims(), "outage-" + i, stranger));
                Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
            }

            using var known = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());

            Assert.Equal(HttpStatusCode.OK, warm.StatusCode);
            Assert.Equal(HttpStatusCode.OK, known.StatusCode);
            // The warm-up fetch was less than a minute ago, so neither the unknown keys nor the
            // known one reach the authorization server.
            Assert.Equal(0, factory.Identity.Requests - requests);
        }
        finally
        {
            factory.Identity.Unreachable = false;
        }
    }

    [Fact]
    public async Task When_the_authorization_server_is_down_tokens_get_401_and_the_secret_and_readiness_still_work()
    {
        await using var host = factory.WithWebHostBuilder(_ => { });
        using var http = host.CreateClient();
        factory.Identity.Unreachable = true;
        try
        {
            using var token = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());
            using var secret = await http.SendInitializeAsync("/mcp", factory.Secret);
            using var ready = await http.GetAsync(new Uri("/readyz", UriKind.Relative));

            Assert.Equal(HttpStatusCode.Unauthorized, token.StatusCode);
            Assert.Equal(HttpStatusCode.OK, secret.StatusCode);
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        }
        finally
        {
            factory.Identity.Unreachable = false;
        }
    }

    [Fact]
    public async Task After_a_failed_fetch_the_next_attempt_waits_a_minute_and_known_keys_keep_working()
    {
        var time = new ManualTime();
        await using var host = WithClock(time);
        using var http = host.CreateClient();
        using var warm = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());
        factory.Identity.Unreachable = true;
        try
        {
            time.Advance(TimeSpan.FromSeconds(61));
            var requests = factory.Identity.Requests;
            using var stranger = RSA.Create(2048);
            var unknown = TestIdentityProvider.Sign(TestIdentityProvider.ValidClaims(), "after-failure", stranger);

            using var first = await http.SendInitializeAsync("/mcp", unknown);
            var afterFailure = factory.Identity.Requests - requests;
            time.Advance(TimeSpan.FromSeconds(2));
            using var known = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());
            using var again = await http.SendInitializeAsync("/mcp", unknown);

            Assert.Equal(HttpStatusCode.OK, warm.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, first.StatusCode);
            Assert.Equal(1, afterFailure);
            Assert.Equal(HttpStatusCode.OK, known.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, again.StatusCode);
            Assert.Equal(1, factory.Identity.Requests - requests);
        }
        finally
        {
            factory.Identity.Unreachable = false;
        }
    }

    [Fact]
    public async Task An_empty_jwks_withdraws_every_key()
    {
        var time = new ManualTime();
        await using var host = WithClock(time);
        using var http = host.CreateClient();
        using var warm = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());
        factory.Identity.ServeEmptyJwks = true;
        try
        {
            time.Advance(TimeSpan.FromMinutes(6));
            using var withdrawn = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());

            Assert.Equal(HttpStatusCode.OK, warm.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, withdrawn.StatusCode);
        }
        finally
        {
            factory.Identity.ServeEmptyJwks = false;
        }
    }

    [Theory]
    [InlineData("<html>not a key set</html>")]
    [InlineData("{}")]
    [InlineData("""{"error":"temporarily_unavailable"}""")]
    [InlineData("""{"keys":{}}""")]
    [InlineData("[]")]
    public async Task A_response_that_is_not_a_jwks_keeps_the_keys_there_are(string body)
    {
        var time = new ManualTime();
        await using var host = WithClock(time);
        using var http = host.CreateClient();
        using var warm = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());
        factory.Identity.JwksBodyOverride = body;
        try
        {
            time.Advance(TimeSpan.FromMinutes(6));
            using var known = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());

            Assert.Equal(HttpStatusCode.OK, warm.StatusCode);
            Assert.Equal(HttpStatusCode.OK, known.StatusCode);
        }
        finally
        {
            factory.Identity.JwksBodyOverride = null;
        }
    }

    [Fact]
    public async Task A_withdrawn_key_stops_being_trusted_once_the_keys_are_due_again()
    {
        var time = new ManualTime();
        await using var host = WithClock(time);
        using var http = host.CreateClient();
        var withdrawn = factory.Identity.Current;
        var token = factory.Identity.CreateToken();
        using var before = await http.SendInitializeAsync("/mcp", token);
        factory.Identity.PublishNewKey();
        factory.Identity.Withdraw(withdrawn.Kid);

        time.Advance(TimeSpan.FromMinutes(4));
        using var stillCached = await http.SendInitializeAsync("/mcp", token);
        time.Advance(TimeSpan.FromMinutes(2));
        using var after = await http.SendInitializeAsync("/mcp", token);

        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal(HttpStatusCode.OK, stillCached.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    [Fact]
    public async Task Keys_are_not_trusted_an_hour_after_the_last_successful_fetch()
    {
        var time = new ManualTime();
        await using var host = WithClock(time);
        using var http = host.CreateClient();
        using var warm = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());
        factory.Identity.Unreachable = true;
        try
        {
            time.Advance(TimeSpan.FromMinutes(59));
            using var within = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());
            time.Advance(TimeSpan.FromMinutes(2));
            using var past = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());

            Assert.Equal(HttpStatusCode.OK, warm.StatusCode);
            Assert.Equal(HttpStatusCode.OK, within.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, past.StatusCode);
        }
        finally
        {
            factory.Identity.Unreachable = false;
        }
    }

    [Fact]
    public async Task A_rotated_key_is_picked_up_also_with_extra_space_after_bearer()
    {
        var time = new ManualTime();
        await using var host = WithClock(time);
        using var http = host.CreateClient();
        using var warm = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());
        factory.Identity.PublishNewKey();
        time.Advance(TimeSpan.FromSeconds(61));

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/mcp", UriKind.Relative))
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""",
                System.Text.Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer  " + factory.Identity.CreateToken());
        using var spaced = await http.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, warm.StatusCode);
        Assert.Equal(HttpStatusCode.OK, spaced.StatusCode);
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> WithClock(ManualTime time) =>
        factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<TimeProvider>(time)));
}
