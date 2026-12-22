using System.Net;
using Angelia.NET.Security;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace Angelia.NET.IntegrationTests.Security;

public sealed class StartupTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void The_host_refuses_to_start_with_neither_oauth_nor_a_secret(string blank)
    {
        using var unconfigured = factory.WithWebHostBuilder(b => b
            .UseSetting(SharedSecret.ConfigurationKey, blank)
            .UseSetting(OAuthOptions.AuthorityKey, blank)
            .UseSetting(OAuthOptions.ResourceKey, blank)
            .UseSetting(OAuthOptions.RequiredGroupKey, blank));

        var error = Assert.Throws<InvalidOperationException>(() => unconfigured.CreateClient());

        Assert.Contains("Angelia__Secret", error.Message, StringComparison.Ordinal);
        Assert.Contains("Angelia__OAuth__Authority", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(OAuthOptions.AuthorityKey)]
    [InlineData(OAuthOptions.ResourceKey)]
    [InlineData(OAuthOptions.RequiredGroupKey)]
    public void The_host_refuses_to_start_with_oauth_only_partly_configured(string missing)
    {
        using var partial = factory.WithWebHostBuilder(b => b.UseSetting(missing, ""));

        var error = Assert.Throws<InvalidOperationException>(() => partial.CreateClient());

        Assert.Contains("only partly configured", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(OAuthOptions.AuthorityKey, "http://auth.test/realms/test")]
    [InlineData(OAuthOptions.AuthorityKey, "auth.test/realms/test")]
    [InlineData(OAuthOptions.ResourceKey, "http://angelia.test/mcp")]
    [InlineData(OAuthOptions.ResourceKey, "https://angelia.test/mcp?x=1")]
    public void The_host_refuses_to_start_with_an_oauth_url_that_is_not_https(string key, string value)
    {
        using var wrong = factory.WithWebHostBuilder(b => b.UseSetting(key, value));

        var error = Assert.Throws<InvalidOperationException>(() => wrong.CreateClient());

        Assert.Contains("absolute https URL", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_host_starts_with_oauth_only_and_then_refuses_the_secret()
    {
        await using var oauthOnly = factory.WithWebHostBuilder(b => b.UseSetting(SharedSecret.ConfigurationKey, ""));
        using var http = oauthOnly.CreateClient();

        using var token = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());
        using var secret = await http.SendInitializeAsync("/mcp", factory.Secret);
        using var path = await http.SendInitializeAsync("/mcp/" + factory.Secret, bearer: null);

        Assert.Equal(HttpStatusCode.OK, token.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, secret.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, path.StatusCode);
    }

    [Fact]
    public async Task The_host_starts_with_the_secret_only_and_then_refuses_tokens()
    {
        await using var secretOnly = factory.WithWebHostBuilder(b => b
            .UseSetting(OAuthOptions.AuthorityKey, "")
            .UseSetting(OAuthOptions.ResourceKey, "")
            .UseSetting(OAuthOptions.RequiredGroupKey, ""));
        using var http = secretOnly.CreateClient();

        using var secret = await http.SendInitializeAsync("/mcp", factory.Secret);
        using var token = await http.SendInitializeAsync("/mcp", factory.Identity.CreateToken());
        using var metadata = await http.GetAsync(new Uri("/.well-known/oauth-protected-resource", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, secret.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, token.StatusCode);
        Assert.Equal("Bearer", string.Join(", ", token.Headers.NonValidated["WWW-Authenticate"]));
        Assert.Equal(HttpStatusCode.Unauthorized, metadata.StatusCode);
    }
}
