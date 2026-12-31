using Angelia.NET.Agent.Configuration;
using Angelia.NET.Agent.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

namespace Angelia.NET.Agent;

/// <summary>
/// The worker agent: it reads its config, connects out to an Angelia.NET server and reports that this machine is there.
/// It opens no port.
/// </summary>
internal static class AgentProgram
{
    /// <summary>What sysexits.h calls a configuration error. The user service does not restart the agent after it.</summary>
    public const int ConfigurationError = 78;

    private const string Usage = "Usage: Angelia.NET.Agent [--config <file>]";

    public static async Task<int> Main(string[] args)
    {
        if (ConfigPath(args) is not { } path)
        {
            await Console.Error.WriteLineAsync(Usage).ConfigureAwait(false);
            return ConfigurationError;
        }

        var settings = AgentConfigFile.Load(path, Environment.GetEnvironmentVariable);
        if (!settings.IsSuccess)
        {
            await Console.Error.WriteLineAsync($"The agent refuses to start. {settings.Error}").ConfigureAwait(false);
            return ConfigurationError;
        }

        // Empty: no appsettings.json from the current folder and no environment variables that change how the agent runs.
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Logging.AddSimpleConsole(options =>
        {
            options.SingleLine = true;
            options.ColorBehavior = LoggerColorBehavior.Disabled;
        });
        AddAgent(builder.Services, settings.Value, ServerConnection.CreateHandler(settings.Value.Server));
        using var host = builder.Build();
        await host.RunAsync().ConfigureAwait(false);
        return 0;
    }

    /// <summary>Everything the agent runs, with <paramref name="handler"/> as its way to the server.</summary>
    internal static void AddAgent(IServiceCollection services, AgentSettings settings, HttpMessageHandler handler)
    {
        services.AddSingleton(settings);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => new ServerConnection(settings, handler));
        services.AddSingleton<IWorkerApi>(sp => sp.GetRequiredService<ServerConnection>().Api);
        services.AddHostedService<HeartbeatService>();
    }

    /// <summary>The path after <c>--config</c>, the default path without it, or null when the arguments make no sense.</summary>
    private static string? ConfigPath(string[] args) => args switch
    {
        [] => AgentConfigFile.DefaultPath,
        ["--config", { Length: > 0 } path] => path,
        _ => null,
    };
}
