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

/// <summary>
/// Asks the agent on <see cref="Machine"/> to start a session in the folder with the key <see cref="Folder"/>, for the
/// token subject <see cref="Owner"/>. Exactly one of <see cref="Goal"/> and <see cref="Prompt"/> is set.
/// </summary>
public readonly record struct SpawnSessionCommand(
    string Machine,
    string Folder,
    string? Name,
    string? Goal,
    string? Prompt,
    string Owner)
    : IRequest<Result<SpawnSessionResult, string>>;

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
        if (Refusal(cmd) is { } refusal)
        {
            return Result<SpawnSessionResult, string>.Failure(refusal);
        }

        if (machines.Find(cmd.Machine) is not { } machine)
        {
            return Result<SpawnSessionResult, string>.Failure($"There is no machine '{cmd.Machine}'. list_machines shows the machines.");
        }

        if (!machine.Online)
        {
            return Result<SpawnSessionResult, string>.Failure($"The machine '{machine.Name}' is offline, so nothing was started.");
        }

        if (!machine.Folders.Contains(cmd.Folder, StringComparer.Ordinal))
        {
            return Result<SpawnSessionResult, string>.Failure(
                $"The machine '{machine.Name}' has no folder '{cmd.Folder}'. Its folders are: {string.Join(", ", machine.Folders)}.");
        }

        // The id is random, so the channel of a session cannot be guessed from that of another.
        var id = RandomNumberGenerator.GetHexString(16, lowercase: true);
        var channel = "session-" + id;
        var name = cmd.Name ?? $"{cmd.Folder}-{id[..6]}";
        using (await gate.EnterAsync(ct).ConfigureAwait(false))
        {
            await lifecycle.ExpireAsync(ct).ConfigureAwait(false);
            if (await CountActiveAsync(machine.Name, ct).ConfigureAwait(false) >= machine.MaxSessions)
            {
                return Result<SpawnSessionResult, string>.Failure(
                    $"The machine '{machine.Name}' is at its maximum of {machine.MaxSessions} sessions, so nothing was started. Stop a session first.");
            }

            // Not cancelled halfway, because then nobody would know whether there is a request.
            await InsertAsync(id, cmd.Owner, machine.Name, cmd.Folder, name, cmd.Goal, cmd.Prompt, channel, CancellationToken.None).ConfigureAwait(false);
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

    private static string? Refusal(SpawnSessionCommand cmd) => (cmd.Goal, cmd.Prompt) switch
    {
        (null, null) => "Give a 'goal' or a 'prompt'.",
        (not null, not null) => "Give a 'goal' or a 'prompt', not both.",
        ({ } goal, null) => SessionText.CheckGoal(goal),
        (null, { } prompt) => SessionText.CheckPrompt(prompt),
    }
    ?? (cmd.Name is null ? null : SessionText.CheckName(cmd.Name));

    [Command("SELECT count(*) FROM sessions WHERE machine = @machine AND status IN ('starting', 'running')", Kind = CommandKind.Scalar)]
    private partial Task<long> CountActiveAsync(string machine, CancellationToken ct);

    [Command("""
        INSERT INTO sessions (id, owner_sub, machine, folder, name, goal, prompt, channel, status)
        VALUES (@id, @owner, @machine, @folder, @name, @goal, @prompt, @channel, 'starting')
        """)]
    private partial Task<int> InsertAsync(
        string id, string owner, string machine, string folder, string name, string? goal, string? prompt, string channel, CancellationToken ct);
}

public static class SpawnSessionTool
{
    private static readonly string[] Arguments = ["machine", "folder", "name", "goal", "prompt"];

    public static McpTool Tool { get; } = new(
        new Tool
        {
            Name = "spawn_session",
            Description =
                "Start a Claude Code session on a machine from list_machines, in one of its folders. Give a goal, which the " +
                "session works on turn after turn until it is met, or a prompt, which it does once. Returns the session's id " +
                "and its channel. The session posts one message there that starts with 'Result: done', 'Result: failed' or " +
                "'Result: blocked'; with a prompt it can post one that starts with 'Waiting:' and a question first. Listen " +
                "with wait on that channel, check list_sessions when nothing comes, and call stop_session when the work is done.",
            InputSchema = JsonElement.Parse($$"""
                {
                  "type": "object",
                  "properties": {
                    "machine": { "type": "string", "description": "The name of an online machine." },
                    "folder": { "type": "string", "description": "The key of one of the machine's folders." },
                    "name": { "type": "string", "description": "The name of the session in the Claude app. Without it the server makes one from the folder.", "maxLength": {{SessionText.MaxName}} },
                    "goal": { "type": "string", "description": "The condition the session works towards. It must be something the session can show, and can hold a limit such as 'or stop after 20 turns'.", "maxLength": {{SessionText.MaxGoal}} },
                    "prompt": { "type": "string", "description": "A task the session does once. It must not start with '/'.", "maxLength": {{SessionText.MaxPrompt}} }
                  },
                  "required": ["machine", "folder"],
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
        var command = new SpawnSessionCommand(
            args.RequiredString("machine"),
            args.RequiredString("folder"),
            args.OptionalString("name"),
            args.OptionalString("goal"),
            args.OptionalString("prompt"),
            caller.RequiredSubject);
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
