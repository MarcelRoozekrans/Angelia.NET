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
        await using var host = factory.WithWebHostBuilder(_ => { });
        using var http = host.CreateClient();
        using var before = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());

        factory.Identity.PublishNewKey();
        var fetches = factory.Identity.JwksFetches;
        using var after = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());

        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        Assert.Equal(1, factory.Identity.JwksFetches - fetches);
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
            // One refresh, and it fails at its first request, the OpenID configuration. Reopening the
            // gate after a minute is covered by RefreshGateTests with a manual clock.
            Assert.InRange(factory.Identity.Requests - requests, 0, 1);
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
}
