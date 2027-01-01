using Microsoft.Extensions.Hosting;

namespace Angelia.NET.Agent.Sessions;

/// <summary>
/// Takes over the sessions that ran before the agent started, and then keeps the state of every session right. It is
/// the first service, so what the server says about a session is only heard once the agent knows its own.
/// </summary>
internal sealed class WatchService(SessionManager sessions, Worktrees worktrees, SessionWork work, SessionTimings timings, TimeProvider time) : BackgroundService
{
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var session in await sessions.TakeOverAsync(cancellationToken).ConfigureAwait(false))
        {
            work.Run(session.Id, ct => sessions.FinishStartAsync(session, error: null, ct));
        }

        foreach (var id in sessions.LeftBehind())
        {
            work.Run(id, ct => sessions.StopAsync(id, ct));
        }

        work.Run("", worktrees.CleanUpAsync);
        await base.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(timings.Poll, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            foreach (var session in sessions.Sessions)
            {
                if (sessions.Refresh(session))
                {
                    work.Run(session.Id, ct => sessions.StopAsync(session.Id, ct));
                }
            }
        }
    }
}
