using System.Data.Async;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using ZeroAlloc.ORM;

namespace Angelia.NET.Persistence;

/// <summary>
/// Readiness: PostgreSQL answers a query. Registered with the <see cref="ReadyTag"/> tag, so only
/// <c>/readyz</c> runs it; <c>/healthz</c> stays a liveness check, and an orchestrator that restarts
/// unhealthy containers does not restart the server during a database outage.
/// </summary>
public sealed partial class DatabaseHealthCheck(IAsyncDbConnection conn) : IHealthCheck
{
    public const string Name = "postgres";
    public const string ReadyTag = "ready";

    /// <summary>A readiness probe gets an answer within this time, also when the database hangs.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await PingAsync(cancellationToken).ConfigureAwait(false);
        return HealthCheckResult.Healthy();
    }

    [Query("SELECT 1")]
    private partial Task<int> PingAsync(CancellationToken ct);
}
