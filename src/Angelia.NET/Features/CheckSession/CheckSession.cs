using System.Text.Json;
using Angelia.NET.Common;
using Angelia.NET.Mcp;
using Angelia.NET.Workers;
using ModelContextProtocol.Protocol;
using ZeroAlloc.Inject;
using ZeroAlloc.Results;

namespace Angelia.NET.Features.CheckSession;

#pragma warning disable MA0048 // Vertical-slice convention: request, handler, result and tool co-located.

/// <summary>Asks the agent on a machine whether the session of <see cref="Request"/> could start. It starts nothing and stores nothing.</summary>
public readonly record struct CheckSessionCommand(SessionRequest Request) : IRequest<Result<CheckSessionResult, string>>;

/// <param name="Ready">Whether no point failed.</param>
/// <param name="Points">Every point that the agent looked at.</param>
public sealed record CheckSessionResult(bool Ready, IReadOnlyList<CheckPoint> Points);

[Scoped]
public sealed class CheckSessionHandler(Machines machines, Checks checks, WorkerSignals workers, SessionTimeouts timeouts)
    : IRequestHandler<CheckSessionCommand, Result<CheckSessionResult, string>>
{
    private const string OlderAgent = "Its agent may also be older than this server, and then it does not know this check: update the agent.";

    public async ValueTask<Result<CheckSessionResult, string>> Handle(CheckSessionCommand cmd, CancellationToken ct)
    {
        var machine = cmd.Request.FindMachine(machines);
        if (!machine.IsSuccess)
        {
            var offline = string.Equals(machine.Error, SessionRequest.Offline(cmd.Request.Machine), StringComparison.Ordinal);
            return Result<CheckSessionResult, string>.Failure(offline ? $"{machine.Error} {OlderAgent}" : machine.Error);
        }

        var (id, answer) = checks.Open(machine.Value.Name, cmd.Request.Folder, cmd.Request.Tools);
        try
        {
            workers.Notify(machine.Value.Name);
            var points = await answer.WaitAsync(timeouts.Answer, ct).ConfigureAwait(false);
            return Result<CheckSessionResult, string>.Success(
                new CheckSessionResult(!points.Any(static p => string.Equals(p.Outcome, CheckPoint.Failed, StringComparison.Ordinal)), points));
        }
        catch (TimeoutException)
        {
            return Result<CheckSessionResult, string>.Failure(
                $"The machine '{machine.Value.Name}' did not answer the check in time, so it is not known whether a session can start. Nothing was started. {OlderAgent}");
        }
        finally
        {
            checks.Close(id);
        }
    }
}

public static class CheckSessionTool
{
    public static McpTool Tool { get; } = new(
        new Tool
        {
            Name = "check_session",
            Description =
                "Ask whether a session could start on a machine and work without asking anything, before spawn_session. It " +
                "takes the same input and starts nothing. Returns ready, and every point that the machine looked at with its " +
                "outcome (ok, failed or not_checked) and, for a failed one, what to do on the machine. It is ready when no point " +
                "failed.",
            InputSchema = JsonElement.Parse(SessionRequest.Schema("Each one is a point of its own.")),
        },
        InvokeAsync,
        SpawnClientsOnly: true);

    private static async ValueTask<CallToolResult> InvokeAsync(
        IServiceProvider services, IDictionary<string, JsonElement>? arguments, ToolCaller caller, CancellationToken ct)
    {
        var args = new ToolArguments(arguments);
        var command = new CheckSessionCommand(SessionRequest.Read(args));
        if (args.HasErrors)
        {
            return ToolResults.Error(args.Errors);
        }

        var result = await services.GetRequiredService<IMediator>().Send(command, ct).ConfigureAwait(false);
        return result.IsSuccess
            ? ToolResults.Json(result.Value, JsonContext.Default.CheckSessionResult)
            : ToolResults.Error(result.Error);
    }
}
