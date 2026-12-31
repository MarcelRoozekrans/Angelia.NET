using System.Data.Async;
using ZeroAlloc.ORM;

namespace Angelia.NET.Workers;

/// <summary>What the slices for sessions share: waiting for a status, and ending requests that nobody will answer.</summary>
public sealed partial class SessionLifecycle(IAsyncDbConnection conn, SessionSignals signals, SessionTimeouts timeouts)
{
    /// <summary>How long a request to start a session can be fetched. After that nobody waits for it, so it must not start any more.</summary>
    public const int FetchableSeconds = 60;

    /// <summary>
    /// How long a fetched session can be starting without a new report. The answer to the fetch got lost, or the agent
    /// ended. The session may run all the same, so it can still be stopped, and an agent that reports later is believed.
    /// </summary>
    public const int UnreportedSeconds = 300;

    /// <summary>The state of a session once <paramref name="done"/> holds for it, or its state when the time runs out.</summary>
    public async ValueTask<SessionState> WaitAsync(string id, Func<SessionState, bool> done, CancellationToken ct)
    {
        var states = await signals.WaitAsync(
            id,
            async token => await StateAsync(id, token).ConfigureAwait(false) is { } state && done(state) ? [state] : (IReadOnlyList<SessionState>)[],
            timeouts.Answer,
            ct).ConfigureAwait(false);
        return states.Count > 0 ? states[0] : await NowAsync(id, ct).ConfigureAwait(false);
    }

    /// <summary>The state of a session that exists.</summary>
    public async ValueTask<SessionState> NowAsync(string id, CancellationToken ct) =>
        (await StateAsync(id, ct).ConfigureAwait(false))!;

    /// <summary>
    /// Takes back a request to start a session that the agent has not fetched, so it never starts. False when the agent
    /// has it already. The fetch and this change the same row, so only one of the two happens.
    /// </summary>
    public async ValueTask<bool> WithdrawAsync(string id, string status, string? error, CancellationToken ct) =>
        await WithdrawRowAsync(id, status, error, ct).ConfigureAwait(false) > 0;

    /// <summary>Marks the sessions as failed that were never fetched in time, or about which the agent never reported.</summary>
    public async ValueTask ExpireAsync(CancellationToken ct) =>
        await ExpireRowsAsync(FetchableSeconds, UnreportedSeconds, ct).ConfigureAwait(false);

    [Query("SELECT status, error, unreported FROM sessions WHERE id = @id")]
    private partial Task<SessionState?> StateAsync(string id, CancellationToken ct);

    [Command("UPDATE sessions SET status = @status, error = @error WHERE id = @id AND status = 'starting' AND spawn_fetched_at IS NULL")]
    private partial Task<int> WithdrawRowAsync(string id, string status, string? error, CancellationToken ct);

    [Command("""
        UPDATE sessions
        SET status = 'failed',
            error = CASE WHEN spawn_fetched_at IS NULL
              THEN 'The machine did not pick up the request, so nothing was started.'
              ELSE 'The machine picked up the request and reported nothing more about it.' END,
            unreported = spawn_fetched_at IS NOT NULL
        WHERE status = 'starting'
          AND ((spawn_fetched_at IS NULL AND started_at <= now() - make_interval(secs => @fetchable))
            OR (spawn_fetched_at IS NOT NULL AND COALESCE(reported_at, spawn_fetched_at) <= now() - make_interval(secs => @unreported)))
        """)]
    private partial Task<int> ExpireRowsAsync(int fetchable, int unreported, CancellationToken ct);
}
