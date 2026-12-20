using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace Angelia.NET.IntegrationTests.Security;

public sealed class SharedSecretTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    private const string Initialize =
        """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""";

    [Fact]
    public async Task A_bearer_header_on_mcp_is_accepted()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        await using var client = await factory.ConnectAsync("/mcp", factory.Secret, cts.Token);
        var tools = await client.ListToolsAsync(cancellationToken: cts.Token);

        Assert.NotEmpty(tools);
    }

    [Fact]
    public async Task The_secret_as_a_path_segment_without_a_header_is_accepted()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        await using var client = await factory.ConnectAsync("/mcp/" + factory.Secret, bearer: null, cts.Token);
        var id = await client.PostAsync("path-secret", "connector", "hello", cts.Token);
        var messages = await client.ReadAsync("path-secret", 0, null, cts.Token);

        Assert.Contains(messages, m => m.GetProperty("id").GetInt64() == id);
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

        using var response = await SendInitializeAsync(http, path, bearer);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_wrong_path_secret_gets_401_even_with_the_right_header()
    {
        using var http = factory.CreateClient();

        using var response = await SendInitializeAsync(http, "/mcp/wrong", factory.Secret);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_secret_with_a_different_case_or_an_extra_character_gets_401()
    {
        using var http = factory.CreateClient();

        using var upper = await SendInitializeAsync(http, "/mcp", factory.Secret.ToUpperInvariant());
        using var longer = await SendInitializeAsync(http, "/mcp/" + factory.Secret + "x", null);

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

        using var byPath = await SendInitializeAsync(http, "/mcp/" + factory.Secret, null);
        using var byHeader = await SendInitializeAsync(http, "/mcp", factory.Secret);
        using var wrong = await SendInitializeAsync(http, "/mcp/" + factory.Secret[..^1], factory.Secret[..^1]);

        Assert.Equal(HttpStatusCode.OK, byPath.StatusCode);
        Assert.Equal(HttpStatusCode.OK, byHeader.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        var almost = factory.Secret[..^1];
        Assert.DoesNotContain(factory.Logs, l => l.Message.Contains(almost, StringComparison.Ordinal));
        Assert.NotEmpty(factory.Logs);
        lock (spans)
        {
            Assert.Contains(spans, s => string.Equals(s.Source.Name, "Microsoft.AspNetCore", StringComparison.Ordinal));
            Assert.DoesNotContain(spans, s =>
                s.DisplayName.Contains(almost, StringComparison.Ordinal) ||
                s.TagObjects.Any(t => t.Value?.ToString()?.Contains(almost, StringComparison.Ordinal) == true));
        }
    }

    private static async Task<HttpResponseMessage> SendInitializeAsync(HttpClient http, string path, string? bearer)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative))
        {
            Content = new StringContent(Initialize, Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        return await http.SendAsync(request);
    }
}
