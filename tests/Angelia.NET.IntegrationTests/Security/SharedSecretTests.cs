using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace Angelia.NET.IntegrationTests.Security;

public sealed class SharedSecretTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    [Fact]
    public async Task The_secret_is_not_also_validated_as_a_token()
    {
        using var http = factory.CreateClient();
        var before = factory.Logs.Count(l => l.Message.StartsWith("Rejected an access token", StringComparison.Ordinal));

        using var response = await http.SendInitializeAsync("/mcp", factory.Secret);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(before, factory.Logs.Count(l => l.Message.StartsWith("Rejected an access token", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_bearer_header_on_mcp_is_accepted()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        await using var client = await factory.ConnectAsync("/mcp", factory.Secret, cts.Token);
        var tools = await client.ListToolsAsync(cancellationToken: cts.Token);

        Assert.NotEmpty(tools);
    }

    [Fact]
    public async Task The_removed_path_form_gets_401_with_the_challenge_even_with_the_right_secret()
    {
        using var http = factory.CreateClient();

        using var bare = await http.SendInitializeAsync("/mcp/" + factory.Secret, bearer: null);
        using var deeper = await http.SendInitializeAsync("/mcp/" + factory.Secret + "/more", bearer: null);
        using var plain = await http.SendInitializeAsync("/mcp", bearer: null);

        Assert.Equal(HttpStatusCode.Unauthorized, bare.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, deeper.StatusCode);
        Assert.Equal(
            string.Join(", ", plain.Headers.NonValidated["WWW-Authenticate"]),
            string.Join(", ", bare.Headers.NonValidated["WWW-Authenticate"]));
        Assert.Contains("resource_metadata=", string.Join(", ", bare.Headers.NonValidated["WWW-Authenticate"]), StringComparison.Ordinal);
    }

    public static TheoryData<string, string?> Refused => new()
    {
        { "/mcp", null },
        { "/mcp", "wrong" },
        { "/mcp", "" },
        { "/mcp/wrong", null },
        { "/mcp/", null },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task A_missing_or_wrong_secret_gets_401(string path, string? bearer)
    {
        using var http = factory.CreateClient();

        using var response = await http.SendInitializeAsync(path, bearer);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_secret_with_a_different_case_or_an_extra_character_gets_401()
    {
        using var http = factory.CreateClient();

        using var upper = await http.SendInitializeAsync("/mcp", factory.Secret.ToUpperInvariant());
        using var longer = await http.SendInitializeAsync("/mcp", factory.Secret + "x");

        Assert.Equal(HttpStatusCode.Unauthorized, upper.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, longer.StatusCode);
    }

    [Fact]
    public async Task Any_other_path_without_the_secret_gets_401()
    {
        using var http = factory.CreateClient();

        using var response = await http.GetAsync(new Uri("/anything", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_health_check_answers_without_the_secret()
    {
        using var http = factory.CreateClient();

        using var response = await http.GetAsync(new Uri("/healthz", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task The_secret_never_reaches_the_log_or_a_trace()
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
            .UseSetting("Logging:LogLevel:Microsoft.AspNetCore", "Trace")
            .UseSetting("Logging:LogLevel:Microsoft.AspNetCore.Hosting.Diagnostics", "Trace"));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var http = verbose.CreateClient();

        // The removed route with the real secret, as a client that was not reconfigured sends it.
        using var byPath = await http.SendInitializeAsync("/mcp/" + factory.Secret, null);
        // A client that added the header but still has the old URL: refused before routing, whose
        // Debug output would print the path.
        using var byBoth = await http.SendInitializeAsync("/mcp/" + factory.Secret, factory.Secret);
        using var byHeader = await http.SendInitializeAsync("/mcp", factory.Secret);
        using var wrong = await http.SendInitializeAsync("/mcp/" + factory.Secret[..^1], factory.Secret[..^1]);

        Assert.Equal(HttpStatusCode.Unauthorized, byPath.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, byBoth.StatusCode);
        Assert.Equal(HttpStatusCode.OK, byHeader.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        var almost = factory.Secret[..^1];
        Assert.DoesNotContain(factory.Logs, l => l.Message.Contains(almost, StringComparison.Ordinal));
        lock (spans)
        {
            Assert.Contains(spans, s => s.TagObjects.Any(t =>
                string.Equals(t.Key, "url.path", StringComparison.Ordinal) && string.Equals(t.Value as string, "/mcp/{secret}", StringComparison.Ordinal)));
        }

        Assert.NotEmpty(factory.Logs);
        lock (spans)
        {
            Assert.Contains(spans, s => string.Equals(s.Source.Name, "Microsoft.AspNetCore", StringComparison.Ordinal));
            Assert.DoesNotContain(spans, s =>
                s.DisplayName.Contains(almost, StringComparison.Ordinal) ||
                s.TagObjects.Any(t => t.Value?.ToString()?.Contains(almost, StringComparison.Ordinal) == true));
        }
    }
}
