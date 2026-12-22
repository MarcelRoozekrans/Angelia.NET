using Angelia.NET.Common;
using Angelia.NET.Mcp;
using Angelia.NET.Persistence;
using Angelia.NET.Security;
using System.Data.Async;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);

// Fail closed: with neither OAuth nor a shared secret, or with OAuth only partly configured, the
// server does not start (product-line ADR-231).
var access = AccessSettings.FromConfiguration(builder.Configuration);
var connectionString = Storage.GetConnectionString(builder.Configuration);

// A claude.ai connector puts the secret in the path, /mcp/<secret>. The hosting diagnostics log
// every request's full path at Information before any middleware runs, so they stay at Warning
// whatever the configuration says. AccessGate rewrites the path before anything else logs it.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);

// Readiness checks PostgreSQL; see DatabaseHealthCheck. The factory runs in the scope of each
// health-check run, so the check gets the scoped connection, with no reflection.
builder.Services.AddHealthChecks().Add(new HealthCheckRegistration(
    DatabaseHealthCheck.Name,
    static services => new DatabaseHealthCheck(services.GetRequiredService<IAsyncDbConnection>()),
    HealthStatus.Unhealthy,
    [DatabaseHealthCheck.ReadyTag],
    DatabaseHealthCheck.Timeout));
builder.Services.AddAngelia();
builder.Services.AddStorage(connectionString);
builder.Services.AddAngeliaMcpServer(McpTools.All);
if (access.OAuth is { } oauth)
{
    builder.Services.AddAccessTokens(oauth);
}

// ---------------------------------------------------------------------------
// OpenTelemetry: traces and metrics. Every mediator Send opens a mediator.send
// span on the "ZeroAlloc.Mediator" source, and ZeroAlloc.Mediator.Telemetry
// records its counter and histogram on the meter of the same name.
//
// Telemetry is a helper, so it fails open: Development writes to the console,
// and otherwise spans and metrics go to OTLP only when
// OTEL_EXPORTER_OTLP_ENDPOINT is set. Without it nothing is exported.
// ---------------------------------------------------------------------------
var traceSampleRatio = builder.Configuration.GetValue<double?>("Telemetry:TraceSampleRatio") ?? 1.0;
var consoleTelemetry = builder.Environment.IsDevelopment();
var otlpTelemetry = !string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);

builder.Services.AddOpenTelemetry()
    .WithTracing(t =>
    {
        t.SetSampler(new ParentBasedSampler(new TraceIdRatioBasedSampler(traceSampleRatio)))
            // The request span records the path before AccessGate rewrites it, so a secret in
            // the path is replaced there too.
            .AddAspNetCoreInstrumentation(o => o.EnrichWithHttpRequest = static (activity, request) =>
                activity.SetTag("url.path", SecretRedaction.RedactPath(request.Path)))
            .AddSource(Telemetry.MediatorSourceName)
            .AddSource(Telemetry.SourceName);
        if (consoleTelemetry)
        {
            t.AddConsoleExporter();
        }

        if (otlpTelemetry)
        {
            t.AddOtlpExporter();
        }
    })
    .WithMetrics(m =>
    {
        m.AddAspNetCoreInstrumentation()
            .AddMeter(Telemetry.MediatorSourceName)
            .AddMeter(Telemetry.SourceName);
        if (consoleTelemetry)
        {
            m.AddConsoleExporter();
        }

        if (otlpTelemetry)
        {
            m.AddOtlpExporter();
        }
    });

var app = builder.Build();

// The schema is current before the first request: the plain SQL migrations run at start-up.
var applied = await Storage.MigrateAsync(connectionString, app.Lifetime.ApplicationStopping).ConfigureAwait(false);
StartupLog.MigrationsApplied(app.Logger, applied);

// Before routing, so the gate can turn /mcp/<secret> into /mcp before an endpoint is chosen.
app.UseAccessGate(access);
app.UseRouting();

app.MapMcp("/mcp");
if (access.OAuth is { } resource)
{
    app.MapProtectedResourceMetadata(resource);
}

// Liveness: the process answers; no check runs, so a database outage does not get the server
// restarted. Readiness: PostgreSQL answers too. Both are open and return only the status.
app.MapHealthChecks("/healthz", new HealthCheckOptions { Predicate = static _ => false });
app.MapHealthChecks("/readyz", new HealthCheckOptions
{
    Predicate = static check => check.Tags.Contains(DatabaseHealthCheck.ReadyTag),
});

await app.RunAsync().ConfigureAwait(false);

/// <summary>
/// Exposed so <c>WebApplicationFactory&lt;Program&gt;</c> can host the server in integration tests.
/// </summary>
public partial class Program { }
