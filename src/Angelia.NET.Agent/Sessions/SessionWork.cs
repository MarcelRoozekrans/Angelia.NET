using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Angelia.NET.Agent.Sessions;

/// <summary>
/// Runs the starts and stops of sessions and the checks next to each other, so one that is slow holds up nothing else. One that fails
/// is logged and does not end the agent, and with it the care for every other session.
/// </summary>
internal sealed class SessionWork(SessionManager sessions, IHostApplicationLifetime lifetime, ILogger<SessionWork> logger)
{
    private readonly ConcurrentDictionary<Task, byte> _running = new();

    /// <summary>Starts <paramref name="work"/> for one session or check and returns at once.</summary>
    public void Run(string id, Func<CancellationToken, Task> work)
    {
        var handled = HandleAsync(id, work, lifetime.ApplicationStopping);
        _running.TryAdd(handled, 0);
        _ = handled.ContinueWith(t => _running.TryRemove(t, out _), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>Waits for everything that runs.</summary>
    public Task WhenDoneAsync() => Task.WhenAll(_running.Keys);

    private async Task HandleAsync(string id, Func<CancellationToken, Task> work, CancellationToken stopping)
    {
        try
        {
            await work(stopping).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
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
