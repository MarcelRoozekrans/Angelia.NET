using System.Data.Async;
using Angelia.NET.Common;
using Angelia.NET.Workers;
using ZeroAlloc.Inject;
using ZeroAlloc.ORM;
using ZeroAlloc.Results;

namespace Angelia.NET.Features.FetchRequests;

#pragma warning disable MA0048 // Vertical-slice convention: request, handler, body and endpoint co-located.

/// <summary>Hands the agent on <see cref="Machine"/> its open requests, each of them once, and waits up to <see cref="Timeout"/> for one.</summary>
public readonly record struct FetchRequestsCommand(string Machine, TimeSpan Timeout) : IRequest<Result<FetchResult, WorkerFailure>>;

/// <summary>What an agent sends.</summary>
/// <param name="TimeoutSeconds">How long to wait when there is no request, from 0 to 50 seconds.</param>
public sealed record FetchRequest(int TimeoutSeconds)
{
    /// <summary>As for <c>wait</c>: a longer call would outlive the timeouts of proxies.</summary>
    public const int MaxTimeoutSeconds = 50;
}

/// <summary>The requests for a machine. Every list is empty when none came in time.</summary>
/// <param name="Spawn">The sessions to start.</param>
/// <param name="Stop">The ids of the sessions to stop.</param>
/// <param name="Check">The checks to do. An older agent does not read them.</param>
public sealed record FetchResult(IReadOnlyList<SpawnOrder> Spawn, IReadOnlyList<string> Stop, IReadOnlyList<CheckOrder> Check);

/// <summary>
/// A session to start. Exactly one of <paramref name="Goal"/> and <paramref name="Prompt"/> is set; both are text of the hub.
/// <paramref name="Tools"/> are names to check before the start. An older agent does not read them.
/// </summary>
public sealed record SpawnOrder(string Id, string Folder, string Name, string? Goal, string? Prompt, string Channel, IReadOnlyList<string> Tools);

[Scoped]
public sealed partial class FetchRequestsHandler(IAsyncDbConnection conn, WorkerSignals signals, Checks checks)
    : IRequestHandler<FetchRequestsCommand, Result<FetchResult, WorkerFailure>>
{
    public async ValueTask<Result<FetchResult, WorkerFailure>> Handle(FetchRequestsCommand cmd, CancellationToken ct)
    {
        // Only look while waiting. Taking a request is the last step, because a wait that ends just then would drop it.
        if (cmd.Timeout > TimeSpan.Zero)
        {
            await signals.WaitAsync(cmd.Machine, token => OpenAsync(cmd.Machine, token), cmd.Timeout, ct).ConfigureAwait(false);
        }

        // An agent that went away gets nothing, so its requests stay for its next call.
        ct.ThrowIfCancellationRequested();
        return Result<FetchResult, WorkerFailure>.Success(await TakeAsync(cmd.Machine, ct).ConfigureAwait(false));
    }

    /// <summary>Takes the spawns and the stops together, so when one of the two cannot be taken both stay for the next fetch.</summary>
    private async ValueTask<FetchResult> TakeAsync(string machine, CancellationToken ct)
    {
        await conn.OpenAsync(ct).ConfigureAwait(false);
        try
        {
            var transaction = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var spawn = await TakeSpawnsAsync(machine, SessionLifecycle.FetchableSeconds, transaction, ct).ConfigureAwait(false);
                var stop = await TakeStopsAsync(machine, transaction, ct).ConfigureAwait(false);

                // Not cancelled halfway, because then nobody would know whether the requests are taken.
                ct.ThrowIfCancellationRequested();
                await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);

                // Last, because checks are in memory and would not come back when the transaction fails.
                return new FetchResult([.. spawn.Select(ToOrder)], [.. stop.Select(s => s.Id)], checks.Take(machine));
            }
        }
        finally
        {
            await conn.CloseAsync().ConfigureAwait(false);
        }
    }

    private static SpawnOrder ToOrder(SpawnRow row) =>
        new(row.Id, row.Folder, row.Name, row.Goal, row.Prompt, row.Channel, row.Tools.Split('\n', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Something when there is a request. What it is does not matter: it is taken later.</summary>
    private async ValueTask<IReadOnlyList<SessionId>> OpenAsync(string machine, CancellationToken ct) =>
        checks.HasOpen(machine) ? [new SessionId("")] : await ListOpenAsync(machine, SessionLifecycle.FetchableSeconds, ct).ConfigureAwait(false);

    [Query("""
        SELECT id
        FROM sessions
        WHERE machine = @machine
          AND ((status = 'starting' AND spawn_fetched_at IS NULL AND started_at > now() - make_interval(secs => @fetchable))
            OR (stop_requested_at IS NOT NULL AND stop_fetched_at IS NULL))
        LIMIT 1
        """)]
    private partial Task<IReadOnlyList<SessionId>> ListOpenAsync(string machine, int fetchable, CancellationToken ct);

    // The mark and the answer are one statement, so of two fetches at the same time only one gets a request.
    [Query("""
        UPDATE sessions
        SET spawn_fetched_at = now()
        WHERE machine = @machine AND status = 'starting' AND spawn_fetched_at IS NULL AND started_at > now() - make_interval(secs => @fetchable)
        RETURNING id, folder, name, goal, prompt, channel, tools
        """)]
    private partial Task<IReadOnlyList<SpawnRow>> TakeSpawnsAsync(string machine, int fetchable, IAsyncDbTransaction transaction, CancellationToken ct);

    [Query("""
        UPDATE sessions
        SET stop_fetched_at = now()
        WHERE machine = @machine AND stop_requested_at IS NOT NULL AND stop_fetched_at IS NULL
        RETURNING id
        """)]
    private partial Task<IReadOnlyList<SessionId>> TakeStopsAsync(string machine, IAsyncDbTransaction transaction, CancellationToken ct);

    private sealed record SessionId(string Id);

    private sealed record SpawnRow(string Id, string Folder, string Name, string? Goal, string? Prompt, string Channel, string Tools);
}

public static class FetchRequestsEndpoint
{
    private static readonly string Limits = $$"""{ "timeout_seconds": { "minimum": 0, "maximum": {{FetchRequest.MaxTimeoutSeconds}} } }""";

    public static void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapWorkerPost(
            "requests",
            "Take the open requests for the machine: sessions to start, sessions to stop and checks to do. Each request is handed out once. Waits up to timeout_seconds, from 0 to 50, when there is none.",
            WorkerJsonContext.Default.FetchRequest,
            Limits,
            WorkerJsonContext.Default.FetchResult,
            static (context, machine, request) => context.RequestServices.GetRequiredService<IMediator>().Send(
                new FetchRequestsCommand(machine, TimeSpan.FromSeconds(Math.Clamp(request.TimeoutSeconds, 0, FetchRequest.MaxTimeoutSeconds))),
                context.RequestAborted));
}
