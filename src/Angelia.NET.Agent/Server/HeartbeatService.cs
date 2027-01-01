using System.Diagnostics;
using Angelia.NET.Agent.Configuration;
using Angelia.NET.Agent.Sessions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Angelia.NET.Agent.Server;

/// <summary>
/// Reports to the server at every interval that this machine is there. A failed report is simply followed by the next
/// one, so the agent is back by itself when the server is. The answer says which sessions the server takes for running,
/// and how long ago each posted its result: the ones that are gone or done are then stopped.
/// </summary>
internal sealed class HeartbeatService(
    IWorkerApi api, AgentSettings settings, SessionManager sessions, SessionWork work, TimeProvider time, ILogger<HeartbeatService> logger) : BackgroundService
{
    private readonly HeartbeatRequest _request = new(
        [.. settings.Folders.Keys.Order(StringComparer.Ordinal)], settings.MaxSessions, (int)settings.Heartbeat.TotalSeconds);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        AgentLog.Started(logger, AgentProgram.Version, settings.Machine, settings.Server);
        using var timer = new PeriodicTimer(settings.Heartbeat, time);
        var problems = new ProblemLog(logger, "The heartbeat");
        do
        {
            problems.Report(await BeatAsync(stoppingToken).ConfigureAwait(false));
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    /// <summary>Sends one report and returns what went wrong, or null.</summary>
    private async Task<string?> BeatAsync(CancellationToken stoppingToken)
    {
        // A report that takes longer than an interval is worth nothing any more; the next one says the same.
        using var deadline = new CancellationTokenSource(settings.Heartbeat, time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, deadline.Token);
        try
        {
            var result = await api.HeartbeatAsync(settings.Machine, _request, either.Token).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                return result.Error.Describe();
            }

            foreach (var id in sessions.ToStop(result.Value.Sessions))
            {
                work.Run(id, ct => sessions.StopAsync(id, ct));
            }

            return null;
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            Debug.Assert(deadline.IsCancellationRequested, "Only the deadline cancels a call that the agent did not.");
            return "the server did not answer in time";
        }
    }
}
