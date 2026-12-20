using Angelia.NET.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Angelia.NET.UnitTests.Security;

public sealed class SharedSecretTests
{
    private static SharedSecret Secret(string? value) =>
        SharedSecret.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal) { [SharedSecret.ConfigurationKey] = value })
            .Build());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t")]
    public void Refuses_a_missing_or_blank_secret(string? value)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Secret(value));

        Assert.Contains("Angelia__Secret", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Matches_only_the_exact_secret()
    {
        var secret = Secret("s3cret-ünicode");

        Assert.True(secret.Matches("s3cret-ünicode"));
        Assert.False(secret.Matches("s3cret-unicode"));
        Assert.False(secret.Matches("S3CRET-ÜNICODE"));
        Assert.False(secret.Matches("s3cret-ünicod"));
        Assert.False(secret.Matches("s3cret-ünicodee"));
        Assert.False(secret.Matches(""));
    }

    [Theory]
    [InlineData("/mcp/abc", "/mcp/{secret}")]
    [InlineData("/mcp/abc/more", "/mcp/{secret}")]
    [InlineData("/mcp", "/mcp")]
    [InlineData("/mcp/", "/mcp/")]
    [InlineData("/healthz", "/healthz")]
    [InlineData("/mcpx/abc", "/mcpx/abc")]
    public void Redacts_whatever_follows_mcp_in_the_path(string path, string expected) =>
        Assert.Equal(expected, SecretRedaction.RedactPath(new PathString(path)));
}
