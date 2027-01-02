using System.Data.Async;
using Angelia.NET.Common;
using Angelia.NET.Workers;
using ZeroAlloc.Inject;
using ZeroAlloc.ORM;
using ZeroAlloc.Results;

namespace Angelia.NET.Features.ReportSession;

#pragma warning disable MA0048 // Vertical-slice convention: request, handler, body and endpoint co-located.

/// <summary>Records what the agent on <see cref="Machine"/> says about its session <see cref="Id"/>. The agent sees the process, so its last report counts.</summary>
public readonly record struct ReportSessionCommand(string Machine, string Id, string Status, string? Link, string? Error, bool WorktreeKept)
    : IRequest<UnitResult<WorkerFailure>>
{
    public const string LinkOrigin = "https://claude.ai";
}

/// <summary>What an agent sends about a session.</summary>
/// <param name="Status">Starting, running, failed or stopped.</param>
/// <param name="Link">The Remote Control link. Without it the link that was reported before stays.</param>
/// <param name="Error">Why the session failed, for the hub.</param>
/// <param name="WorktreeKept">Whether the worktree of a session stayed on the machine when it ended. An older agent makes none and leaves it out.</param>
public sealed record SessionReport(string Status, string? Link = null, string? Error = null, bool WorktreeKept = false)
{
    public const int MaxLinkLength = 300;

    /// <summary>Room for every point of a check that failed, with the advice for each. An older agent sends at most 1,000.</summary>
    public const int MaxErrorLength = 10_000;
}

[Scoped]
public sealed partial class ReportSessionHandler(IAsyncDbConnection conn, SessionSignals signals)
    : IRequestHandler<ReportSessionCommand, UnitResult<WorkerFailure>>
{
    public async ValueTask<UnitResult<WorkerFailure>> Handle(ReportSessionCommand cmd, CancellationToken ct)
    {
        if (!SessionStatus.IsKnown(cmd.Status))
        {
            return UnitResult<WorkerFailure>.Failure(new WorkerFailure("'status' must be starting, running, failed or stopped."));
        }

        if (cmd.Link is not null && !IsLink(cmd.Link))
        {
            return UnitResult<WorkerFailure>.Failure(new WorkerFailure("'link' must be an https link to claude.ai."));
        }

        if (cmd.Error?.Length > SessionReport.MaxErrorLength)
        {
            return UnitResult<WorkerFailure>.Failure(new WorkerFailure($"'error' must be at most {SessionReport.MaxErrorLength} characters."));
        }

        // PostgreSQL cannot store a NUL. The status matters more than the exact text, so that alone is no reason to refuse it.
        var error = cmd.Error?.Replace("\0", "", StringComparison.Ordinal);
        if (await UpdateAsync(cmd.Id, cmd.Machine, cmd.Status, cmd.Link, error, cmd.WorktreeKept, ct).ConfigureAwait(false) == 0)
        {
            return UnitResult<WorkerFailure>.Failure(new WorkerFailure("This machine has no such session.", StatusCodes.Status404NotFound));
        }

        signals.Notify(cmd.Id);
        return UnitResult<WorkerFailure>.Success();
    }

    /// <summary>A hub shows the link to a person, so it leads to claude.ai and nowhere else.</summary>
    private static bool IsLink(string value) =>
        value.Length <= SessionReport.MaxLinkLength
        && !value.Any(char.IsControl)
        && Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && string.Equals(uri.GetLeftPart(UriPartial.Authority), ReportSessionCommand.LinkOrigin, StringComparison.Ordinal);

    [Command("""
        UPDATE sessions
        SET status = @status, link = COALESCE(@link, link), error = @error, worktree_kept = @worktreeKept, reported_at = now(), unreported = false
        WHERE id = @id AND machine = @machine AND spawn_fetched_at IS NOT NULL
        """)]
    private partial Task<int> UpdateAsync(string id, string machine, string status, string? link, string? error, bool worktreeKept, CancellationToken ct);
}

public static class ReportSessionEndpoint
{
    private const string IdParameter = "id";

    private static readonly string Limits = $$"""
        {
          "status": { "enum": ["{{SessionStatus.Starting}}", "{{SessionStatus.Running}}", "{{SessionStatus.Failed}}", "{{SessionStatus.Stopped}}"] },
          "link": { "pattern": "^{{ReportSessionCommand.LinkOrigin.Replace(".", "[.]", StringComparison.Ordinal)}}/", "maxLength": {{SessionReport.MaxLinkLength}} },
          "error": { "maxLength": {{SessionReport.MaxErrorLength}} }
        }
        """;

    public static void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapWorkerPost(
            $"sessions/{{{IdParameter}}}",
            "Report the status of a session on the machine, its Remote Control link, why it failed and whether its worktree stayed when it ended. The last report counts.",
            WorkerJsonContext.Default.SessionReport,
            Limits,
            static (context, machine, request) => context.RequestServices.GetRequiredService<IMediator>().Send(
                new ReportSessionCommand(machine, (string)context.Request.RouteValues[IdParameter]!, request.Status, request.Link, request.Error, request.WorktreeKept),
                context.RequestAborted));
}
