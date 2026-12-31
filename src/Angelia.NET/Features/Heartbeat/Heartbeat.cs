using Angelia.NET.Common;
using Angelia.NET.Security;
using Angelia.NET.Workers;
using ZeroAlloc.Inject;
using ZeroAlloc.Results;

namespace Angelia.NET.Features.Heartbeat;

#pragma warning disable MA0048 // Vertical-slice convention: request, handler, body and endpoint co-located.

/// <summary>Records that the agent on <see cref="Machine"/> is there, and which folders it offers.</summary>
public readonly record struct HeartbeatCommand(string Machine, IReadOnlyList<string> Folders, int IntervalSeconds)
    : IRequest<UnitResult<string>>
{
    public const int MinIntervalSeconds = 1;

    public const int MaxIntervalSeconds = 300;

    public const int MaxFolders = 100;
}

/// <summary>What an agent sends.</summary>
/// <param name="Folders">The keys of the folders a session may be started in.</param>
/// <param name="IntervalSeconds">How often the agent reports; after three missed reports it counts as offline.</param>
public sealed record HeartbeatRequest(IReadOnlyList<string> Folders, int IntervalSeconds);

[Scoped]
public sealed class HeartbeatHandler(Machines machines) : IRequestHandler<HeartbeatCommand, UnitResult<string>>
{
    public ValueTask<UnitResult<string>> Handle(HeartbeatCommand cmd, CancellationToken ct)
    {
        if (cmd.IntervalSeconds is < HeartbeatCommand.MinIntervalSeconds or > HeartbeatCommand.MaxIntervalSeconds)
        {
            return ValueTask.FromResult(UnitResult<string>.Failure(
                $"'interval_seconds' must be from {HeartbeatCommand.MinIntervalSeconds} to {HeartbeatCommand.MaxIntervalSeconds}."));
        }

        if (cmd.Folders.Count is 0 or > HeartbeatCommand.MaxFolders)
        {
            return ValueTask.FromResult(UnitResult<string>.Failure($"'folders' must hold 1 to {HeartbeatCommand.MaxFolders} folder keys."));
        }

        if (!cmd.Folders.All(f => WorkerNames.IsValid(f)))
        {
            return ValueTask.FromResult(UnitResult<string>.Failure($"Each of 'folders' must be a folder key: {WorkerNames.Rule}."));
        }

        machines.Beat(cmd.Machine, cmd.Folders, TimeSpan.FromSeconds(cmd.IntervalSeconds));
        return ValueTask.FromResult(UnitResult<string>.Success());
    }
}

public static class HeartbeatEndpoint
{
    private static readonly string Limits = $$"""
        {
          "folders": { "minItems": 1, "maxItems": {{HeartbeatCommand.MaxFolders}}, "items": { "type": "string", "pattern": "{{WorkerNames.Pattern}}" } },
          "interval_seconds": { "minimum": {{HeartbeatCommand.MinIntervalSeconds}}, "maximum": {{HeartbeatCommand.MaxIntervalSeconds}} }
        }
        """;

    public static void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapWorkerPost(
            "heartbeat",
            "Report that the agent on the machine is there, with the keys of its folders. A machine is offline after three intervals without a report.",
            WorkerJsonContext.Default.HeartbeatRequest,
            Limits,
            static (context, machine, request) => context.RequestServices.GetRequiredService<IMediator>()
                .Send(new HeartbeatCommand(machine, request.Folders, request.IntervalSeconds), context.RequestAborted));
}
