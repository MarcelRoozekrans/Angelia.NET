using System.Collections.Concurrent;
using Angelia.NET.Agent.Configuration;
using Angelia.NET.Agent.Server;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Angelia.NET.Agent.Sessions;

/// <summary>
/// Asks the server for requests, one long call after another, and hands each to the <see cref="SessionManager"/>. The
/// requests run next to each other, so a session that is slow to start does not hold up a stop.
/// </summary>
internal sealed class RequestService(
    IWorkerApi api, AgentSettings settings, SessionManager sessions, SessionTimings timings, ILogger<RequestService> logger) : BackgroundService
{
    /// <summary>What the server allows, and under the time-out of the connection.</summary>
    private static readonly FetchRequest Fetch = new(50);

    private readonly ConcurrentDictionary<Task, byte> _running = new();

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
                    Run(request.Id, sessions.StartAsync(request, stoppingToken), stoppingToken);
                }

                foreach (var id in fetched.Value.Stop)
                {
                    Run(id, sessions.StopAsync(id, stoppingToken), stoppingToken);
                }
            }
        }
        finally
        {
            await Task.WhenAll(_running.Keys).ConfigureAwait(false);
        }
    }

    private void Run(string id, Task work, CancellationToken stoppingToken)
    {
        var handled = HandleAsync(id, work, stoppingToken);
        _running.TryAdd(handled, 0);
        _ = handled.ContinueWith(t => _running.TryRemove(t, out _), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>One request that cannot be handled must not end the agent, and with it every other session.</summary>
    private async Task HandleAsync(string id, Task work, CancellationToken stoppingToken)
    {
        try
        {
            await work.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The agent stops. The sessions go on, and the next start of the agent finds them.
        }
        catch (Exception e)
        {
            AgentLog.RequestFailed(logger, id, e);
            await sessions.FailUnexpectedlyAsync(id).ConfigureAwait(false);
        }
    }
}
