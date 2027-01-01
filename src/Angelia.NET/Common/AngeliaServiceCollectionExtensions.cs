using Angelia.NET.Persistence;
using Angelia.NET.Security;
using Angelia.NET.Workers;
using ZeroAlloc.Mediator.Telemetry;
using ZeroAlloc.Mediator.Validation;

namespace Angelia.NET.Common;

public static class AngeliaServiceCollectionExtensions
{
    /// <summary>
    /// Wires the ZeroAlloc.Mediator pipeline: validation and telemetry. The generated
    /// <c>AddMediator()</c> registers <c>IMediator</c> and every slice handler in this
    /// assembly at compile time, with no assembly scan and no reflection, so it is
    /// Native AOT safe. A new slice needs no line here.
    /// </summary>
    public static IServiceCollection AddAngelia(this IServiceCollection services, WorkerKeys workerKeys)
    {
        services.AddMediator()
                .WithValidation()
                // Referencing ZeroAlloc.Mediator.Telemetry is what puts its TelemetryBehavior
                // in every request pipeline; WithTelemetry() is the documented fluent marker
                // and registers nothing. Program.cs subscribes OpenTelemetry to its meter.
                .WithTelemetry();

        // The validation behavior resolves ValidatorFor<TRequest> from DI and skips
        // requests that have none, so every [Validate] validator must be registered.
        services.AddZeroAllocValidators();

        // ZA.Inject-generated registry: registers every class in this assembly marked
        // [Scoped], which sets the lifetime of the handlers AddMediator() registered.
        services.AddAngeliaNETServices();

        services.AddSingleton<PostGate>();
        services.AddSingleton<SendGate>();
        services.AddSingleton<ChannelSignals>();
        services.AddSingleton<InboxSignals>();
        services.AddSingleton(SessionTimeouts.Default);
        services.AddScoped<SessionLifecycle>();
        services.AddSingleton<SpawnGate>();
        services.AddSingleton<WorkerSignals>();
        services.AddSingleton<SessionSignals>();
        services.AddSingleton<Checks>();
        services.AddSingleton(sp => new Machines(workerKeys, sp.GetService<TimeProvider>() ?? TimeProvider.System));

        return services;
    }
}
