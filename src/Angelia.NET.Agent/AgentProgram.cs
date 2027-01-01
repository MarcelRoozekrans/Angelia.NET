using System.Reflection;
using Angelia.NET.Agent.Configuration;
using Angelia.NET.Agent.Server;
using Angelia.NET.Agent.Sessions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

namespace Angelia.NET.Agent;

/// <summary>
/// The worker agent: it reads its config, connects out to an Angelia.NET server, and starts and stops the Claude Code
/// sessions that a hub asks for. It opens no port.
/// </summary>
internal static class AgentProgram
{
    /// <summary>What sysexits.h calls a configuration error. The user service does not restart the agent after it.</summary>
    public const int ConfigurationError = 78;

    private const string Usage = "Usage: Angelia.NET.Agent [--config <file> | --version]";

    /// <summary>The release this is, without the commit that the build adds to it.</summary>
    internal static string Version { get; } =
        typeof(AgentProgram).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    public static async Task<int> Main(string[] args)
    {
        if (args is [Launcher.Verb, var file])
        {
            return Launcher.Run(file);
        }

        if (args is ["--version"])
        {
            Console.WriteLine(Version);
            return 0;
        }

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

        if (!Tmux.IsInstalled(Environment.GetEnvironmentVariable("PATH")))
        {
            await Console.Error.WriteLineAsync("The agent refuses to start. There is no tmux on the PATH.").ConfigureAwait(false);
            return ConfigurationError;
        }

        var paths = AgentPaths.FromEnvironment(Environment.GetEnvironmentVariable);
        if (!paths.IsSuccess)
        {
            await Console.Error.WriteLineAsync($"The agent refuses to start. {paths.Error}").ConfigureAwait(false);
            return ConfigurationError;
        }

        // Empty: no appsettings.json from the current folder and no environment variables that change how the agent runs.
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Logging.AddSimpleConsole(options =>
        {
            options.SingleLine = true;
            options.ColorBehavior = LoggerColorBehavior.Disabled;
        });
        AddAgent(builder.Services, settings.Value, paths.Value, ServerConnection.CreateHandler(settings.Value.Server));
        using var host = builder.Build();
        await host.RunAsync().ConfigureAwait(false);
        return 0;
    }

    /// <summary>Everything the agent runs, with <paramref name="handler"/> as its way to the server.</summary>
    internal static void AddAgent(IServiceCollection services, AgentSettings settings, AgentPaths paths, HttpMessageHandler handler)
    {
        services.AddSingleton(settings);
        services.AddSingleton(paths);
        services.AddSingleton(SessionTimings.Default);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<Tmux>();
        services.AddSingleton<FolderTrust>();
        services.AddSingleton<FolderCheck>();
        services.AddSingleton<ClaudeCheck>();
        services.AddSingleton<SessionCheck>();
        services.AddSingleton<CheckAnswers>();
        services.AddSingleton<Worktrees>();
        services.AddSingleton<SessionManager>();
        services.AddSingleton<SessionWork>();
        services.AddHostedService<WatchService>();
        services.AddSingleton(_ => new ServerConnection(settings, handler));
        services.AddSingleton<IWorkerApi>(sp => sp.GetRequiredService<ServerConnection>().Api);
        services.AddHostedService<HeartbeatService>();
        services.AddHostedService<RequestService>();
        services.AddHostedService<ReportService>();
    }

    /// <summary>The path after <c>--config</c>, the default path without it, or null when the arguments make no sense.</summary>
    private static string? ConfigPath(string[] args) => args switch
    {
        [] => AgentConfigFile.DefaultPath,
        ["--config", { Length: > 0 } path] => path,
        _ => null,
    };
}
