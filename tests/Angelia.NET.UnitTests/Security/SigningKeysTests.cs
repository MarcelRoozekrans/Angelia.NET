using System.Text;
using Angelia.NET.Security;
using Xunit;

namespace Angelia.NET.UnitTests.Security;

public sealed class SigningKeysTests
{
    private static string Segment(string json) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [Fact]
    public void Reads_the_kid_from_a_jwt_header() =>
        Assert.Equal("key-1", SigningKeys.KidOf(Segment("""{"alg":"RS256","kid":"key-1"}""") + ".payload.signature"));

    [Theory]
    [InlineData("k")]
    [InlineData("k2")]
    [InlineData("k23")]
    [InlineData("k234")]
    public void Reads_the_kid_also_with_spaces_around_the_token_whatever_the_padding(string kid)
    {
        var token = Segment($$"""{"alg":"RS256","kid":"{{kid}}"}""") + ".payload.signature";

        Assert.Equal(kid, SigningKeys.KidOf("  " + token + " "));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-jwt")]
    [InlineData("!!!.payload.signature")]
    [InlineData(".payload.signature")]
    public void Gives_null_for_a_value_that_is_not_a_jwt(string token) =>
        Assert.Null(SigningKeys.KidOf(token));

    [Theory]
    [InlineData("""{"alg":"RS256"}""")]
    [InlineData("""{"kid":7}""")]
    [InlineData("""["kid"]""")]
    [InlineData("{")]
    [InlineData("""{"kid":"\uD800"}""")]
    public void Gives_null_for_a_header_without_a_readable_kid(string header) =>
        Assert.Null(SigningKeys.KidOf(Segment(header) + ".p.s"));

    [Fact]
    public void Reads_a_header_segment_of_up_to_4096_characters()
    {
        // 3072 bytes encode to exactly 4096 characters; 3073 bytes to 4098 once the padding is trimmed.
        static string Header(int bytes)
        {
            const string prefix = """{"kid":"k","x":" """;
            var json = prefix.TrimEnd() + new string('a', bytes - prefix.TrimEnd().Length - 2) + "\"}";
            return Segment(json);
        }

        Assert.Equal(4096, Header(3072).Length);
        Assert.Equal("k", SigningKeys.KidOf(Header(3072) + ".p.s"));
        Assert.Null(SigningKeys.KidOf(Header(3073) + ".p.s"));
    }
}
