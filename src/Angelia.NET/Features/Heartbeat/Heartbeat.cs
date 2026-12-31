using System.Data.Async;
using Angelia.NET.Common;
using Angelia.NET.Security;
using Angelia.NET.Workers;
using ZeroAlloc.Inject;
using ZeroAlloc.ORM;
using ZeroAlloc.Results;

namespace Angelia.NET.Features.Heartbeat;

#pragma warning disable MA0048 // Vertical-slice convention: request, handler, body and endpoint co-located.

/// <summary>Records that the agent on <see cref="Machine"/> is there, and which folders it offers.</summary>
public readonly record struct HeartbeatCommand(string Machine, IReadOnlyList<string> Folders, int MaxSessions, int IntervalSeconds)
    : IRequest<Result<HeartbeatResult, WorkerFailure>>
{
    public const int MinIntervalSeconds = 1;

    public const int MaxIntervalSeconds = 300;

    public const int MaxFolders = 100;

    public const int MaxMaxSessions = 100;
}

/// <summary>What an agent sends.</summary>
/// <param name="Folders">The keys of the folders a session may be started in.</param>
/// <param name="MaxSessions">How many sessions may be starting or running at the same time.</param>
/// <param name="IntervalSeconds">How often the agent reports; after three missed reports it counts as offline.</param>
public sealed record HeartbeatRequest(IReadOnlyList<string> Folders, int MaxSessions, int IntervalSeconds);

/// <summary>What the agent needs to keep its sessions right: which ones the server takes for running.</summary>
/// <param name="Sessions">The sessions on this machine that were last reported as running.</param>
public sealed record HeartbeatResult(IReadOnlyList<RunningSession> Sessions);

/// <param name="Id">The id of the session.</param>
/// <param name="ResultAgeSeconds">How long ago the last result was posted on its channel, or null when there is none.</param>
public sealed record RunningSession(string Id, long? ResultAgeSeconds);

[Scoped]
public sealed partial class HeartbeatHandler(IAsyncDbConnection conn, Machines machines) : IRequestHandler<HeartbeatCommand, Result<HeartbeatResult, WorkerFailure>>
{
    public async ValueTask<Result<HeartbeatResult, WorkerFailure>> Handle(HeartbeatCommand cmd, CancellationToken ct)
    {
        if (cmd.IntervalSeconds is < HeartbeatCommand.MinIntervalSeconds or > HeartbeatCommand.MaxIntervalSeconds)
        {
            return Result<HeartbeatResult, WorkerFailure>.Failure(new WorkerFailure($"'interval_seconds' must be from {HeartbeatCommand.MinIntervalSeconds} to {HeartbeatCommand.MaxIntervalSeconds}."));
        }

        if (cmd.Folders.Count is 0 or > HeartbeatCommand.MaxFolders)
        {
            return Result<HeartbeatResult, WorkerFailure>.Failure(new WorkerFailure($"'folders' must hold 1 to {HeartbeatCommand.MaxFolders} folder keys."));
        }

        if (!cmd.Folders.All(f => WorkerNames.IsValid(f)))
        {
            return Result<HeartbeatResult, WorkerFailure>.Failure(new WorkerFailure($"Each of 'folders' must be a folder key: {WorkerNames.Rule}."));
        }

        if (cmd.MaxSessions is < 1 or > HeartbeatCommand.MaxMaxSessions)
        {
            return Result<HeartbeatResult, WorkerFailure>.Failure(new WorkerFailure($"'max_sessions' must be from 1 to {HeartbeatCommand.MaxMaxSessions}."));
        }

        machines.Beat(cmd.Machine, cmd.Folders, cmd.MaxSessions, TimeSpan.FromSeconds(cmd.IntervalSeconds));
        return Result<HeartbeatResult, WorkerFailure>.Success(
            new HeartbeatResult(await ListRunningAsync(cmd.Machine, SessionMessages.ResultPattern, ct).ConfigureAwait(false)));
    }

    // The age and not the time, so the clocks of the two machines do not have to agree.
    [Query("""
        SELECT s.id,
          (SELECT GREATEST(0, EXTRACT(EPOCH FROM now() - max(m.posted_at)))::bigint
           FROM messages m WHERE m.channel = s.channel AND m.body ~* @resultPattern HAVING max(m.posted_at) IS NOT NULL) AS result_age_seconds
        FROM sessions s
        WHERE s.machine = @machine AND s.status = 'running'
        ORDER BY s.id
        """)]
    private partial Task<IReadOnlyList<RunningSession>> ListRunningAsync(string machine, string resultPattern, CancellationToken ct);
}

public static class HeartbeatEndpoint
{
    private static readonly string Limits = $$"""
        {
          "folders": { "minItems": 1, "maxItems": {{HeartbeatCommand.MaxFolders}}, "items": { "type": "string", "pattern": "{{WorkerNames.Pattern}}" } },
          "max_sessions": { "minimum": 1, "maximum": {{HeartbeatCommand.MaxMaxSessions}} },
          "interval_seconds": { "minimum": {{HeartbeatCommand.MinIntervalSeconds}}, "maximum": {{HeartbeatCommand.MaxIntervalSeconds}} }
        }
        """;

    public static void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapWorkerPost(
            "heartbeat",
            "Report that the agent on the machine is there, with the keys of its folders and its maximum number of sessions. A machine is offline after three intervals without a report. The answer lists its sessions that were last reported as running, and how long ago each posted its result.",
            WorkerJsonContext.Default.HeartbeatRequest,
            Limits,
            WorkerJsonContext.Default.HeartbeatResult,
            static (context, machine, request) => context.RequestServices.GetRequiredService<IMediator>()
                .Send(new HeartbeatCommand(machine, request.Folders, request.MaxSessions, request.IntervalSeconds), context.RequestAborted));
}
