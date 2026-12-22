using Angelia.NET.Security;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Angelia.NET.UnitTests.Security;

public sealed class OAuthOptionsTests
{
    private static IConfiguration Configuration(string? authority, string? resource, string? group, string? secret = null) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                [OAuthOptions.AuthorityKey] = authority,
                [OAuthOptions.ResourceKey] = resource,
                [OAuthOptions.RequiredGroupKey] = group,
                [SharedSecret.ConfigurationKey] = secret,
            })
            .Build();

    [Fact]
    public void None_of_the_settings_means_no_oauth() =>
        Assert.Null(OAuthOptions.FromConfiguration(Configuration(null, " ", "")));

    [Fact]
    public void All_settings_give_the_resource_and_the_metadata_url()
    {
        var oauth = OAuthOptions.FromConfiguration(Configuration("https://auth.example/realms/r", "https://host.example/mcp", "angelia-users"))!;

        Assert.Equal("https://auth.example/realms/r", oauth.Authority);
        Assert.Equal("https://host.example/mcp", oauth.Resource);
        Assert.Equal("angelia-users", oauth.RequiredGroup);
        Assert.Equal("/.well-known/oauth-protected-resource/mcp", oauth.ResourceMetadataPath);
        Assert.Equal("https://host.example/.well-known/oauth-protected-resource/mcp", oauth.ResourceMetadataUrl);
    }

    [Fact]
    public void The_resource_stays_as_configured_also_with_an_explicit_port()
    {
        var oauth = OAuthOptions.FromConfiguration(Configuration("https://auth.example/realms/r", "https://host.example:443/mcp", "g"))!;

        Assert.Equal("https://host.example:443/mcp", oauth.Resource);
        Assert.Equal("https://host.example/.well-known/oauth-protected-resource/mcp", oauth.ResourceMetadataUrl);
    }

    [Theory]
    [InlineData("https://auth.example/realms/r", null, null)]
    [InlineData(null, "https://host.example/mcp", "g")]
    [InlineData("https://auth.example/realms/r", "https://host.example/mcp", " ")]
    public void Some_of_the_settings_refuse_to_start(string? authority, string? resource, string? group)
    {
        var error = Assert.Throws<InvalidOperationException>(() => OAuthOptions.FromConfiguration(Configuration(authority, resource, group)));

        Assert.Contains("only partly configured", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://auth.example/realms/r", "https://host.example/mcp")]
    [InlineData("https://auth.example/realms/r", "/mcp")]
    [InlineData("https://auth.example/realms/r", "https://host.example/mcp#x")]
    public void A_url_that_is_not_absolute_https_refuses_to_start(string authority, string resource) =>
        Assert.Throws<InvalidOperationException>(() => OAuthOptions.FromConfiguration(Configuration(authority, resource, "g")));

    [Fact]
    public void Neither_oauth_nor_a_secret_refuses_to_start()
    {
        var error = Assert.Throws<InvalidOperationException>(() => AccessSettings.FromConfiguration(Configuration(null, null, null)));

        Assert.Contains("Angelia__Secret", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Either_oauth_or_a_secret_is_enough()
    {
        var secretOnly = AccessSettings.FromConfiguration(Configuration(null, null, null, "s"));
        var oauthOnly = AccessSettings.FromConfiguration(Configuration("https://auth.example/realms/r", "https://host.example/mcp", "g"));

        Assert.NotNull(secretOnly.Secret);
        Assert.Null(secretOnly.OAuth);
        Assert.Null(oauthOnly.Secret);
        Assert.NotNull(oauthOnly.OAuth);
    }
}
