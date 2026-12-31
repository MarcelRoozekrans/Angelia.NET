using System.Net;
using Angelia.NET.Agent.Configuration;
using Angelia.NET.Agent.Server;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ZeroAlloc.Rest;

namespace Angelia.NET.Agent.Sessions;

/// <summary>
/// Tells the server about every session whose state differs from what the server was last told. A report that does not
/// arrive is sent again until it does, so an outage delays a report and never loses it.
/// </summary>
internal sealed class ReportService(
    IWorkerApi api, AgentSettings settings, SessionManager sessions, SessionTimings timings, TimeProvider time, ILogger<ReportService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var problems = new ProblemLog(logger, "Reporting sessions");
        using var timer = new PeriodicTimer(timings.Poll, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            foreach (var session in sessions.Sessions.Where(static s => s.State != s.Reported))
            {
                var problem = await ReportAsync(session, stoppingToken).ConfigureAwait(false);
                problems.Report(problem);
                if (problem is not null)
                {
                    await Task.Delay(timings.Retry, stoppingToken).ConfigureAwait(false);
                    break;
                }
            }
        }
    }

    /// <summary>Reports one session, and returns what went wrong, or null.</summary>
    private async Task<string?> ReportAsync(AgentSession session, CancellationToken stoppingToken)
    {
        var state = session.State;
        var result = await api.ReportAsync(settings.Machine, session.Id, state, stoppingToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            // Saying it again would not change these two, and would hold up the reports of other sessions.
            switch (result.Error)
            {
                case { Kind: HttpErrorKind.Status, StatusCode: HttpStatusCode.NotFound }:
                    AgentLog.UnknownSession(logger, session.Id);
                    break;
                case { Kind: HttpErrorKind.Status, StatusCode: HttpStatusCode.BadRequest }:
                    AgentLog.ReportRefused(logger, session.Id, result.Error.Describe());
                    break;
                default:
                    return result.Error.Describe();
            }
        }

        session.Reported = state;
        if (session.HasEnded && session.State == state)
        {
            sessions.Forget(session);
        }

        return null;
    }
}
