using System.Diagnostics;
using System.Net;
using Angelia.NET.Security;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace Angelia.NET.IntegrationTests.Security;

/// <summary>What a worker key opens and what it does not, and who else gets into the worker endpoints.</summary>
public sealed class WorkerKeyTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    [Fact]
    public async Task A_key_reports_for_its_own_machine_only()
    {
        using var http = factory.CreateClient();

        using var own = await http.PostWorkerAsync(AngeliaFactory.OtherMachine, "heartbeat", WorkerRequests.Heartbeat, factory.OtherWorkerKey);
        using var other = await http.PostWorkerAsync(AngeliaFactory.Machine, "heartbeat", WorkerRequests.Heartbeat, factory.OtherWorkerKey);
        using var unknown = await http.PostWorkerAsync("machine-three", "heartbeat", WorkerRequests.Heartbeat, factory.OtherWorkerKey);
        using var otherCase = await http.PostWorkerAsync(AngeliaFactory.OtherMachine.ToUpperInvariant(), "heartbeat", WorkerRequests.Heartbeat, factory.OtherWorkerKey);

        Assert.Equal(HttpStatusCode.NoContent, own.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, otherCase.StatusCode);
    }

    [Theory]
    [InlineData("/workers")]
    [InlineData("/Workers")]
    [InlineData("/WORKERS")]
    public async Task The_worker_endpoints_refuse_every_other_credential(string prefix)
    {
        using var http = factory.CreateClient();
        string?[] credentials =
        [
            null, "wrong", factory.Secret, factory.InboxKey, factory.Identity.CreateToken(), factory.Identity.CreateHubToken(),
            AngeliaFactory.HashOf(factory.WorkerKey),
        ];

        foreach (var credential in credentials)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"{prefix}/{AngeliaFactory.Machine}/heartbeat", UriKind.Relative))
            {
                Content = new StringContent(WorkerRequests.Heartbeat, System.Text.Encoding.UTF8, "application/json"),
            };
            if (credential is not null)
            {
                request.Headers.Authorization = new("Bearer", credential);
            }

            using var response = await http.SendAsync(request);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("Bearer", response.Headers.WwwAuthenticate.ToString());
        }
    }

    [Theory]
    [InlineData("/mcp")]
    [InlineData("/MCP")]
    public async Task A_key_does_not_reach_the_mcp_endpoint(string path)
    {
        using var http = factory.CreateClient();

        using var initialize = await http.SendInitializeAsync(path, factory.WorkerKey);
        using var invalid = await http.SendInitializeAsync(path, "wrong");

        Assert.Equal(HttpStatusCode.Unauthorized, initialize.StatusCode);
        Assert.Equal(invalid.Headers.WwwAuthenticate.ToString(), initialize.Headers.WwwAuthenticate.ToString());
        foreach (var tool in Angelia.NET.Mcp.McpTools.All)
        {
            using var call = await http.SendToolCallAsync(tool.Definition.Name, factory.WorkerKey);
            Assert.Equal(HttpStatusCode.Unauthorized, call.StatusCode);
        }
    }

    [Fact]
    public async Task A_key_never_reaches_the_log_a_trace_or_an_error_response()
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
            .UseSetting("Logging:LogLevel:Microsoft.AspNetCore", "Trace"));
        using var http = verbose.CreateClient();
        var almost = factory.WorkerKey[..^1];

        using var accepted = await http.PostWorkerAsync(AngeliaFactory.Machine, "heartbeat", WorkerRequests.Heartbeat, factory.WorkerKey);
        using var otherMachine = await http.PostWorkerAsync(AngeliaFactory.OtherMachine, "heartbeat", WorkerRequests.Heartbeat, factory.WorkerKey);
        using var badBody = await http.PostWorkerAsync(AngeliaFactory.Machine, "heartbeat", $$"""{"folders":"{{factory.WorkerKey}}"}""", factory.WorkerKey);
        using var wrong = await http.PostWorkerAsync(AngeliaFactory.Machine, "heartbeat", WorkerRequests.Heartbeat, almost);
        using var onMcp = await http.SendInitializeAsync("/mcp", factory.WorkerKey);

        Assert.Equal(
            [HttpStatusCode.NoContent, HttpStatusCode.Forbidden, HttpStatusCode.BadRequest, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized],
            new[] { accepted, otherMachine, badBody, wrong, onMcp }.Select(r => r.StatusCode));
        foreach (var response in new[] { accepted, otherMachine, badBody, wrong, onMcp })
        {
            Assert.DoesNotContain(almost, response.Headers + await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.NotEmpty(factory.Logs);
        Assert.DoesNotContain(factory.Logs, l => (l.Message + l.Exception).Contains(almost, StringComparison.Ordinal));
        lock (spans)
        {
            Assert.Contains(spans, s => string.Equals(s.Source.Name, "Microsoft.AspNetCore", StringComparison.Ordinal));
            Assert.DoesNotContain(spans, s =>
                s.DisplayName.Contains(almost, StringComparison.Ordinal) ||
                s.TagObjects.Any(t => t.Value?.ToString()?.Contains(almost, StringComparison.Ordinal) == true));
        }
    }

    [Fact]
    public void The_host_refuses_to_start_with_only_worker_keys_or_an_invalid_entry()
    {
        using var keysOnly = factory.WithWebHostBuilder(b => b
            .UseSetting(SharedSecret.ConfigurationKey, "")
            .UseSetting(OAuthOptions.AuthorityKey, "")
            .UseSetting(OAuthOptions.ResourceKey, "")
            .UseSetting(OAuthOptions.RequiredGroupKey, ""));
        using var noHash = factory.WithWebHostBuilder(b => b.UseSetting($"{WorkerKeys.ConfigurationKey}:1:Sha256", ""));

        Assert.Contains("Neither OAuth nor a shared secret", Assert.Throws<InvalidOperationException>(() => keysOnly.CreateClient()).Message, StringComparison.Ordinal);
        Assert.Contains("Angelia__Workers__1__Sha256", Assert.Throws<InvalidOperationException>(() => noHash.CreateClient()).Message, StringComparison.Ordinal);
    }
}
