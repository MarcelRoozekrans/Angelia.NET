using Angelia.NET.Common;
using Angelia.NET.Workers;
using ZeroAlloc.Inject;
using ZeroAlloc.Results;

namespace Angelia.NET.Features.AnswerCheck;

#pragma warning disable MA0048 // Vertical-slice convention: request, handler, body and endpoint co-located.

/// <summary>What the agent on <see cref="Machine"/> found for the check <see cref="Id"/>, for the hub that waits for it.</summary>
public readonly record struct AnswerCheckCommand(string Machine, string Id, IReadOnlyList<CheckPoint> Points) : IRequest<UnitResult<WorkerFailure>>;

/// <summary>What an agent sends about a check.</summary>
/// <param name="Points">Everything it looked at, in the order in which a hub sees it.</param>
public sealed record CheckReport(IReadOnlyList<CheckPoint> Points)
{
    public const int MaxPoints = 50;
}

[Scoped]
public sealed class AnswerCheckHandler(Checks checks) : IRequestHandler<AnswerCheckCommand, UnitResult<WorkerFailure>>
{
    public ValueTask<UnitResult<WorkerFailure>> Handle(AnswerCheckCommand cmd, CancellationToken ct) => ValueTask.FromResult(Answer(cmd));

    private UnitResult<WorkerFailure> Answer(AnswerCheckCommand cmd)
    {
        // JSON can hold a null in a list whose type does not allow it.
        if (cmd.Points.Count is 0 or > CheckReport.MaxPoints || !cmd.Points.All(static p => p is not null && p.IsValid()))
        {
            return UnitResult<WorkerFailure>.Failure(new WorkerFailure(
                $"'points' must be 1 to {CheckReport.MaxPoints} points, each with a name of at most {CheckPoint.MaxNameLength} characters, an outcome of ok, failed or not_checked, and an advice of at most {CheckPoint.MaxAdviceLength} characters."));
        }

        return checks.Answer(cmd.Machine, cmd.Id, cmd.Points)
            ? UnitResult<WorkerFailure>.Success()
            : UnitResult<WorkerFailure>.Failure(new WorkerFailure("Nobody waits for an answer of this machine to such a check.", StatusCodes.Status404NotFound));
    }
}

public static class AnswerCheckEndpoint
{
    private const string IdParameter = "id";

    private static readonly string Limits = $$"""
        {
          "points": {
            "minItems": 1,
            "maxItems": {{CheckReport.MaxPoints}},
            "items": {
              "properties": {
                "name": { "minLength": 1, "maxLength": {{CheckPoint.MaxNameLength}} },
                "outcome": { "enum": ["{{CheckPoint.Ok}}", "{{CheckPoint.Failed}}", "{{CheckPoint.NotChecked}}"] },
                "advice": { "maxLength": {{CheckPoint.MaxAdviceLength}} }
              }
            }
          }
        }
        """;

    public static void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapWorkerPost(
            $"checks/{{{IdParameter}}}",
            "Answer a check: every point that the agent looked at, with its outcome, ok, failed or not_checked, and for a failed one what to do. A check can be answered once, while the hub waits for it.",
            WorkerJsonContext.Default.CheckReport,
            Limits,
            static (context, machine, request) => context.RequestServices.GetRequiredService<IMediator>().Send(
                new AnswerCheckCommand(machine, (string)context.Request.RouteValues[IdParameter]!, request.Points),
                context.RequestAborted));
}
