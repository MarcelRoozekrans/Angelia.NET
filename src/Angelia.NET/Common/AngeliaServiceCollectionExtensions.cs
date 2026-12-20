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
    public static IServiceCollection AddAngelia(this IServiceCollection services)
    {
        services.AddMediator()
                .WithValidation()
                // Referencing ZeroAlloc.Mediator.Telemetry is what puts its TelemetryBehavior
                // in every request pipeline; WithTelemetry() is the documented fluent marker
                // and registers nothing. Program.cs subscribes OpenTelemetry to its meter.
                .WithTelemetry();

        return services;
    }
}
