using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace Angelia.NET.IntegrationTests.Security;

public sealed class StartupTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void The_host_refuses_to_start_without_a_secret(string secret)
    {
        using var unconfigured = factory.WithWebHostBuilder(b => b.UseSetting("Angelia:Secret", secret));

        var error = Assert.Throws<InvalidOperationException>(() => unconfigured.CreateClient());

        Assert.Contains("Angelia__Secret", error.Message, StringComparison.Ordinal);
    }
}
