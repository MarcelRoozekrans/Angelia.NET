using System.Net;
using Angelia.NET.Agent.Server;
using Angelia.NET.Agent.Sessions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Angelia.NET.Agent.Tests.Sessions;

/// <summary>Fetching requests and reporting what became of them.</summary>
public sealed class ServicesTests : IDisposable
{
    private readonly string _a1 = StandIn.NewId();
    private readonly string _a2 = StandIn.NewId();
    private readonly StandIn _claude = new();
    private readonly FakeApi _api = new();
    private readonly CancellationTokenSource _cts = new(TimeSpan.FromSeconds(60));

    public void Dispose()
    {
        _claude.Dispose();
        _cts.Dispose();
    }

    [Fact]
    public async Task Requests_are_handled_after_a_failed_fetch_and_a_report_is_sent_until_it_arrives()
    {
        _api.Requests.Enqueue(null);
        _api.Requests.Enqueue(new FetchResponse([new SpawnRequest(_a1, "app", "x", "g", null, "session-" + _a1), new SpawnRequest(_a2, "nope", "x", "g", null, "session-" + _a2)], []));
        _api.Answers.Enqueue(HttpStatusCode.BadGateway);
        _api.Answers.Enqueue(HttpStatusCode.BadGateway);

        await RunAsync(async manager =>
        {
            // Two that failed, on either session, and then one that arrived for each.
            await UntilAsync(() => _api.Reports.Count >= 4);
            Assert.Contains(_api.Reports, r => string.Equals(r.Id, _a2, StringComparison.Ordinal) && string.Equals(r.Report.Status, "failed", StringComparison.Ordinal));
            Assert.Contains(_api.Reports, r => string.Equals(r.Id, _a1, StringComparison.Ordinal) && string.Equals(r.Report.Status, "running", StringComparison.Ordinal));

            _api.Requests.Enqueue(new FetchResponse([], [_a1]));
            await UntilAsync(() => manager.Sessions.Count == 0);
        });

        var last = _api.Reports.Last();
        Assert.Equal(_a1, last.Id);
        Assert.Equal("stopped", last.Report.Status);
        Assert.Equal(5, _api.Reports.Count);
    }

    [Fact]
    public async Task A_session_that_the_server_does_not_know_is_reported_once()
    {
        _api.Answers.Enqueue(HttpStatusCode.NotFound);
        _api.Requests.Enqueue(new FetchResponse([], ["gone"]));

        await RunAsync(async manager =>
        {
            await UntilAsync(() => !_api.Reports.IsEmpty && manager.Sessions.Count == 0);
            await Task.Delay(300, _cts.Token);
        });

        Assert.Equal(("gone", new SessionReport("stopped")), Assert.Single(_api.Reports));
    }

    private async Task UntilAsync(Func<bool> condition)
    {
        while (!condition())
        {
            await Task.Delay(20, _cts.Token);
        }
    }

    private async Task RunAsync(Func<SessionManager, Task> test)
    {
        var settings = _claude.Settings();
        var manager = new SessionManager(
            settings, _claude.Paths, StandIn.Timings, new Tmux(_claude.Paths), new FolderTrust(_claude.Paths), new ClaudeSessionFile(_claude.Paths), NullLogger<SessionManager>.Instance);
        using var requests = new RequestService(_api, settings, manager, StandIn.Timings, NullLogger<RequestService>.Instance);
        using var reports = new ReportService(_api, settings, manager, StandIn.Timings, TimeProvider.System, NullLogger<ReportService>.Instance);
        await requests.StartAsync(_cts.Token);
        await reports.StartAsync(_cts.Token);
        await test(manager);
        await requests.StopAsync(_cts.Token);
        await reports.StopAsync(_cts.Token);
    }
}
