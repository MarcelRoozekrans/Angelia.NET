using System.Data.Async;
using System.Security.Cryptography;
using System.Text.Json;
using Angelia.NET.Common;
using Angelia.NET.Mcp;
using Angelia.NET.Workers;
using ModelContextProtocol.Protocol;
using ZeroAlloc.Inject;
using ZeroAlloc.ORM;
using ZeroAlloc.Results;

namespace Angelia.NET.Features.SpawnSession;

#pragma warning disable MA0048 // Vertical-slice convention: request, handler, result and tool co-located.

/// <summary>Asks the agent on a machine to start the session of <see cref="Request"/>, for the token subject <see cref="Owner"/>.</summary>
public readonly record struct SpawnSessionCommand(SessionRequest Request, string Owner) : IRequest<Result<SpawnSessionResult, string>>;

/// <param name="Id">The session's id, for <c>stop_session</c>.</param>
/// <param name="Channel">The channel the session posts on, and nobody else is given.</param>
/// <param name="Name">The name the session has in the Claude app.</param>
/// <param name="Status">Running, or starting when the machine had not confirmed yet.</param>
public sealed record SpawnSessionResult(string Id, string Channel, string Name, string Status);

[Scoped]
public sealed partial class SpawnSessionHandler(
    IAsyncDbConnection conn, Machines machines, SpawnGate gate, WorkerSignals workers, SessionLifecycle lifecycle)
    : IRequestHandler<SpawnSessionCommand, Result<SpawnSessionResult, string>>
{
    private const string NotPickedUp = "The machine did not pick up the request, so nothing was started.";
    private const string CallerGone = "The call ended before the machine picked up the request, so nothing was started.";

    public async ValueTask<Result<SpawnSessionResult, string>> Handle(SpawnSessionCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;
        var found = request.FindMachine(machines);
        if (!found.IsSuccess)
        {
            return Result<SpawnSessionResult, string>.Failure(found.Error);
        }

        var machine = found.Value;

        // The id is random, so the channel of a session cannot be guessed from that of another.
        var id = RandomNumberGenerator.GetHexString(16, lowercase: true);
        var channel = "session-" + id;
        var name = request.Name ?? $"{request.Folder}-{id[..6]}";
        using (await gate.EnterAsync(ct).ConfigureAwait(false))
        {
            await lifecycle.ExpireAsync(ct).ConfigureAwait(false);
            if (await CountActiveAsync(machine.Name, ct).ConfigureAwait(false) >= machine.MaxSessions)
            {
                return Result<SpawnSessionResult, string>.Failure(
                    $"The machine '{machine.Name}' is at its maximum of {machine.MaxSessions} sessions, so nothing was started. Stop a session first.");
            }

            // Not cancelled halfway, because then nobody would know whether there is a request.
            await InsertAsync(
                id, cmd.Owner, machine.Name, request.Folder, name, request.Goal, request.Prompt, channel, string.Join('\n', request.Tools), CancellationToken.None).ConfigureAwait(false);
        }

        workers.Notify(machine.Name);
        var state = await StartedAsync(id, ct).ConfigureAwait(false);
        return string.Equals(state.Status, SessionStatus.Failed, StringComparison.Ordinal)
            ? Result<SpawnSessionResult, string>.Failure($"The session did not start. {state.Error ?? "The machine gave no reason."}")
            : Result<SpawnSessionResult, string>.Success(new SpawnSessionResult(id, channel, name, state.Status));
    }

    /// <summary>What became of the request: the last state of the session, which failed when the request could be taken back.</summary>
    private async ValueTask<SessionState> StartedAsync(string id, CancellationToken ct)
    {
        try
        {
            var state = await lifecycle.WaitAsync(id, static s => !IsStarting(s), ct).ConfigureAwait(false);
            if (!IsStarting(state))
            {
                return state;
            }
        }
        catch (OperationCanceledException)
        {
            // Nobody gets the id any more, so the session must not start when it still can be prevented.
            await lifecycle.WithdrawAsync(id, SessionStatus.Failed, CallerGone, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        // When it cannot be taken back, the agent has it, and may have reported on it since.
        await lifecycle.WithdrawAsync(id, SessionStatus.Failed, NotPickedUp, CancellationToken.None).ConfigureAwait(false);
        return await lifecycle.NowAsync(id, ct).ConfigureAwait(false);
    }

    private static bool IsStarting(SessionState state) => string.Equals(state.Status, SessionStatus.Starting, StringComparison.Ordinal);

    [Command("SELECT count(*) FROM sessions WHERE machine = @machine AND status IN ('starting', 'running')", Kind = CommandKind.Scalar)]
    private partial Task<long> CountActiveAsync(string machine, CancellationToken ct);

    [Command("""
        INSERT INTO sessions (id, owner_sub, machine, folder, name, goal, prompt, channel, tools, status)
        VALUES (@id, @owner, @machine, @folder, @name, @goal, @prompt, @channel, @tools, 'starting')
        """)]
    private partial Task<int> InsertAsync(
        string id, string owner, string machine, string folder, string name, string? goal, string? prompt, string channel, string tools, CancellationToken ct);
}

public static class SpawnSessionTool
{
    public static McpTool Tool { get; } = new(
        new Tool
        {
            Name = "spawn_session",
            Description =
                "Start a Claude Code session on a machine from list_machines, in one of its folders. Give a goal, which the " +
                "session works on turn after turn until it is met, or a prompt, which it does once. The machine first looks " +
                "at the points of check_session, and refuses with every point that failed. Returns the session's id and its channel. The session posts one message there that starts with 'Result: done', 'Result: failed' or " +
                "'Result: blocked'. It never waits for an answer: one that cannot go on says in that message what it needs. Listen " +
                "with wait on that channel, check list_sessions when nothing comes, and call stop_session when the work is done.",
            InputSchema = JsonElement.Parse(SessionRequest.Schema("The session starts only when each one works.")),
        },
        InvokeAsync,
        SpawnClientsOnly: true);

    private static async ValueTask<CallToolResult> InvokeAsync(
        IServiceProvider services, IDictionary<string, JsonElement>? arguments, ToolCaller caller, CancellationToken ct)
    {
        var args = new ToolArguments(arguments);
        var command = new SpawnSessionCommand(SessionRequest.Read(args), caller.RequiredSubject);
        if (args.HasErrors)
        {
            return ToolResults.Error(args.Errors);
        }

        var result = await services.GetRequiredService<IMediator>().Send(command, ct).ConfigureAwait(false);
        return result.IsSuccess
            ? ToolResults.Json(result.Value, JsonContext.Default.SpawnSessionResult)
            : ToolResults.Error(result.Error);
    }
}
