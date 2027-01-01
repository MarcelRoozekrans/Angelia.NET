using System.Data.Async;
using System.Text.Json;
using Angelia.NET.Common;
using Angelia.NET.Mcp;
using Angelia.NET.Workers;
using ModelContextProtocol.Protocol;
using ZeroAlloc.Inject;
using ZeroAlloc.ORM;

namespace Angelia.NET.Features.ListSessions;

#pragma warning disable MA0048 // Vertical-slice convention: request, handler, result and tool co-located.

/// <summary>The sessions that the token subject <see cref="Owner"/> started, newest first, of one machine when <see cref="Machine"/> is given.</summary>
public readonly record struct ListSessionsQuery(string Owner, string? Machine) : IRequest<IReadOnlyList<Session>>
{
    /// <summary>The most sessions one call returns, so the answer stays small once there is a history.</summary>
    public const int MaxSessions = 100;
}

/// <param name="Id">For <c>stop_session</c>.</param>
/// <param name="Machine">The machine it runs on.</param>
/// <param name="Folder">The key of its folder.</param>
/// <param name="Name">Its name in the Claude app.</param>
/// <param name="Status">Starting, running, failed or stopped.</param>
/// <param name="StartedAt">When it was asked for.</param>
/// <param name="Channel">Where it posts its result.</param>
/// <param name="ResultPosted">Whether its channel holds a result.</param>
/// <param name="Link">Its Remote Control link, or null when the machine could not read one.</param>
/// <param name="Error">Why it failed, or null.</param>
/// <param name="WorktreeKept">Whether its worktree stayed on the machine when it ended, because something in it would be lost or because that is not certain.</param>
public sealed record Session(
    string Id,
    string Machine,
    string Folder,
    string Name,
    string Status,
    DateTimeOffset StartedAt,
    string Channel,
    bool ResultPosted,
    string? Link,
    string? Error,
    bool WorktreeKept);

public sealed record ListSessionsResult(IReadOnlyList<Session> Sessions);

[Scoped]
public sealed partial class ListSessionsHandler(IAsyncDbConnection conn, SessionLifecycle lifecycle)
    : IRequestHandler<ListSessionsQuery, IReadOnlyList<Session>>
{
    public async ValueTask<IReadOnlyList<Session>> Handle(ListSessionsQuery query, CancellationToken ct)
    {
        await lifecycle.ExpireAsync(ct).ConfigureAwait(false);
        var rows = await ListAsync(query.Owner, query.Machine, SessionMessages.ResultPattern, ListSessionsQuery.MaxSessions, ct).ConfigureAwait(false);
        return
        [
            .. rows.Select(r => new Session(
                r.Id, r.Machine, r.Folder, r.Name, r.Status, new DateTimeOffset(r.StartedAt, TimeSpan.Zero), r.Channel, r.ResultPosted, r.Link, r.Error, r.WorktreeKept)),
        ];
    }

    // PostgreSQL takes the type of a parameter from its first use, so the comparison comes before IS NULL.
    [Query("""
        SELECT s.id, s.machine, s.folder, s.name, s.status, s.started_at, s.channel,
          EXISTS (SELECT 1 FROM messages m WHERE m.channel = s.channel AND m.body ~* @resultPattern) AS result_posted,
          s.link, s.error, s.worktree_kept
        FROM sessions s
        WHERE s.owner_sub = @owner AND (s.machine = @machine OR @machine IS NULL)
        ORDER BY s.started_at DESC, s.id
        LIMIT @limit
        """)]
    private partial Task<IReadOnlyList<SessionRow>> ListAsync(string owner, string? machine, string resultPattern, int limit, CancellationToken ct);

    private sealed record SessionRow(
        string Id, string Machine, string Folder, string Name, string Status, DateTime StartedAt, string Channel, bool ResultPosted, string? Link, string? Error, bool WorktreeKept);
}

public static class ListSessionsTool
{
    private static readonly string[] Arguments = ["machine"];

    public static McpTool Tool { get; } = new(
        new Tool
        {
            Name = "list_sessions",
            Description =
                "List the sessions you started with spawn_session, newest first, at most 100: id, machine, folder, name, " +
                "status (starting, running, failed or stopped), start time, channel, whether a result was posted there, the " +
                "Remote Control link when there is one, the error of a failed session, and whether the git worktree of a session " +
                "stayed on the machine when it ended, because something in it would be lost, or because that is not certain.",
            InputSchema = JsonElement.Parse("""
                {
                  "type": "object",
                  "properties": {
                    "machine": { "type": "string", "description": "Only the sessions on this machine." }
                  },
                  "additionalProperties": false
                }
                """),
        },
        InvokeAsync,
        SpawnClientsOnly: true);

    private static async ValueTask<CallToolResult> InvokeAsync(
        IServiceProvider services, IDictionary<string, JsonElement>? arguments, ToolCaller caller, CancellationToken ct)
    {
        var args = new ToolArguments(arguments);
        args.AllowOnly(Arguments);
        var query = new ListSessionsQuery(caller.RequiredSubject, args.OptionalString("machine"));
        if (args.HasErrors)
        {
            return ToolResults.Error(args.Errors);
        }

        var sessions = await services.GetRequiredService<IMediator>().Send(query, ct).ConfigureAwait(false);
        return ToolResults.Json(new ListSessionsResult(sessions), JsonContext.Default.ListSessionsResult);
    }
}
