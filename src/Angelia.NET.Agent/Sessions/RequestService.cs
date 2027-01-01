using Angelia.NET.Agent.Configuration;
using Angelia.NET.Agent.Server;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Angelia.NET.Agent.Sessions;

/// <summary>Asks the server for requests, one long call after another, and has the <see cref="SessionManager"/> or <see cref="CheckAnswers"/> handle each.</summary>
internal sealed class RequestService(
    IWorkerApi api, AgentSettings settings, SessionManager sessions, SessionWork work, CheckAnswers checks, SessionTimings timings, ILogger<RequestService> logger) : BackgroundService
{
    /// <summary>What the server allows, and under the time-out of the connection.</summary>
    private static readonly FetchRequest Fetch = new(50);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var problems = new ProblemLog(logger, "Fetching requests");
        try
        {
            while (true)
            {
                var fetched = await api.FetchAsync(settings.Machine, Fetch, stoppingToken).ConfigureAwait(false);
                problems.Report(fetched.IsSuccess ? null : fetched.Error.Describe());
                if (!fetched.IsSuccess)
                {
                    await Task.Delay(timings.Retry, stoppingToken).ConfigureAwait(false);
                    continue;
                }

                foreach (var request in fetched.Value.Spawn)
                {
                    work.Run(request.Id, ct => sessions.StartAsync(request, ct));
                }

                foreach (var id in fetched.Value.Stop)
                {
                    work.Run(id, ct => sessions.StopAsync(id, ct));
                }

                foreach (var check in fetched.Value.Check ?? [])
                {
                    work.Run(check.Id, ct => checks.AnswerAsync(check, ct));
                }
            }
        }
        finally
        {
            await work.WhenDoneAsync().ConfigureAwait(false);
        }
    }
}
