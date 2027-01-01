using ZeroAlloc.Rest;
using ZeroAlloc.Rest.Attributes;
using ZeroAlloc.Results;

namespace Angelia.NET.Agent.Server;

/// <summary>The server's endpoints for agents, as in <c>docs/contract/worker-openapi.json</c>.</summary>
[ZeroAllocRestClient(MaxErrorBodyBytes = 4096)]
internal interface IWorkerApi
{
    [Post("/workers/{machine}/heartbeat")]
    Task<Result<HeartbeatResponse, HttpError>> HeartbeatAsync(string machine, [Body] HeartbeatRequest body, CancellationToken ct);

    [Post("/workers/{machine}/requests")]
    Task<Result<FetchResponse, HttpError>> FetchAsync(string machine, [Body] FetchRequest body, CancellationToken ct);

    [Post("/workers/{machine}/sessions/{id}")]
    Task<UnitResult<HttpError>> ReportAsync(string machine, string id, [Body] SessionReport body, CancellationToken ct);

    [Post("/workers/{machine}/checks/{id}")]
    Task<UnitResult<HttpError>> AnswerAsync(string machine, string id, [Body] CheckReport body, CancellationToken ct);
}
