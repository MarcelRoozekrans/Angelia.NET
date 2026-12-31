using System.Data.Async;
using System.Text.Json;
using Angelia.NET.Common;
using Angelia.NET.Mcp;
using Angelia.NET.Workers;
using ModelContextProtocol.Protocol;
using ZeroAlloc.Inject;
using ZeroAlloc.ORM;
using ZeroAlloc.Results;

namespace Angelia.NET.Features.StopSession;

#pragma warning disable MA0048 // Vertical-slice convention: request, handler, result and tool co-located.

/// <summary>Asks the agent to stop the session <see cref="Id"/>, which the token subject <see cref="Owner"/> must have started.</summary>
public readonly record struct StopSessionCommand(string Id, string Owner) : IRequest<Result<StopSessionResult, string>>;

/// <param name="Id">The session's id.</param>
/// <param name="Status">Stopped, or the status it still had when the machine had not confirmed in time.</param>
public sealed record StopSessionResult(string Id, string Status);

[Scoped]
public sealed partial class StopSessionHandler(IAsyncDbConnection conn, WorkerSignals workers, SessionSignals sessions, SessionLifecycle lifecycle)
    : IRequestHandler<StopSessionCommand, Result<StopSessionResult, string>>
{
    public async ValueTask<Result<StopSessionResult, string>> Handle(StopSessionCommand cmd, CancellationToken ct)
    {
        await lifecycle.ExpireAsync(ct).ConfigureAwait(false);
        if (await FindAsync(cmd.Id, cmd.Owner, ct).ConfigureAwait(false) is not { } session)
        {
            // The same answer for a session of someone else, so it does not tell that it exists.
            return Result<StopSessionResult, string>.Failure($"You did not start a session '{cmd.Id}'. list_sessions shows your sessions.");
        }

        if (new SessionState(session.Status, Error: null, session.Unreported).HasEnded)
        {
            return Result<StopSessionResult, string>.Success(new StopSessionResult(cmd.Id, session.Status));
        }

        // Not fetched yet: it never starts, and the agent has nothing to stop.
        if (await lifecycle.WithdrawAsync(cmd.Id, SessionStatus.Stopped, error: null, ct).ConfigureAwait(false))
        {
            sessions.Notify(cmd.Id);
            return Result<StopSessionResult, string>.Success(new StopSessionResult(cmd.Id, SessionStatus.Stopped));
        }

        await RequestStopAsync(cmd.Id, ct).ConfigureAwait(false);
        workers.Notify(session.Machine);
        var state = await lifecycle.WaitAsync(cmd.Id, static state => state.HasEnded, ct).ConfigureAwait(false);
        return Result<StopSessionResult, string>.Success(new StopSessionResult(cmd.Id, state.Status));
    }

    [Query("SELECT machine, status, unreported FROM sessions WHERE id = @id AND owner_sub = @owner")]
    private partial Task<SessionRow?> FindAsync(string id, string owner, CancellationToken ct);

    // A call is a new request, also when an earlier one was fetched and its answer got lost.
    [Command("UPDATE sessions SET stop_requested_at = now(), stop_fetched_at = NULL WHERE id = @id")]
    private partial Task<int> RequestStopAsync(string id, CancellationToken ct);

    private sealed record SessionRow(string Machine, string Status, bool Unreported);
}

public static class StopSessionTool
{
    private static readonly string[] Arguments = ["id"];

    public static McpTool Tool { get; } = new(
        new Tool
        {
            Name = "stop_session",
            Description =
                "Stop a session that you started with spawn_session: its process ends and its window closes. Returns its " +
                "status, stopped once the machine confirmed. With another status the machine had not confirmed within half " +
                "a minute; list_sessions shows when it did.",
            InputSchema = JsonElement.Parse("""
                {
                  "type": "object",
                  "properties": {
                    "id": { "type": "string", "description": "The session's id, from spawn_session or list_sessions." }
                  },
                  "required": ["id"],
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
        var command = new StopSessionCommand(args.RequiredString("id"), caller.RequiredSubject);
        if (args.HasErrors)
        {
            return ToolResults.Error(args.Errors);
        }

        var result = await services.GetRequiredService<IMediator>().Send(command, ct).ConfigureAwait(false);
        return result.IsSuccess
            ? ToolResults.Json(result.Value, JsonContext.Default.StopSessionResult)
            : ToolResults.Error(result.Error);
    }
}
