using ZeroAlloc.Rest;
using ZeroAlloc.Rest.Attributes;
using ZeroAlloc.Results;

namespace Angelia.NET.Agent.Server;

/// <summary>The server's endpoints for agents, as in <c>docs/contract/worker-openapi.json</c>.</summary>
[ZeroAllocRestClient(MaxErrorBodyBytes = 4096)]
internal interface IWorkerApi
{
    [Post("/workers/{machine}/heartbeat")]
    Task<UnitResult<HttpError>> HeartbeatAsync(string machine, [Body] HeartbeatRequest body, CancellationToken ct);
}
