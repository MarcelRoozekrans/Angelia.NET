namespace Angelia.NET.Agent.Configuration;

/// <summary>The config file as it is written. <see cref="AgentConfigFile"/> checks it and makes <see cref="AgentSettings"/> of it.</summary>
internal sealed record AgentConfig
{
    /// <summary>The address of the Angelia.NET server, without a path.</summary>
    public string? Server { get; init; }

    /// <summary>This machine's name, as in the server's configuration.</summary>
    public string? Machine { get; init; }

    /// <summary>The worker key itself. A file or the environment variable keeps it out of a config that is copied around.</summary>
    public string? WorkerKey { get; init; }

    /// <summary>A file that holds the worker key.</summary>
    public string? WorkerKeyFile { get; init; }

    /// <summary>The full path of the <c>claude</c> command.</summary>
    public string? Claude { get; init; }

    /// <summary>The permission mode of every session.</summary>
    public string? PermissionMode { get; init; }

    /// <summary>How many sessions may run at the same time.</summary>
    public int? MaxSessions { get; init; }

    /// <summary>The folders a session may start in: a short key and the full path of each.</summary>
    public Dictionary<string, string?>? Folders { get; init; }

    /// <summary>How long a session that posted its result stays open.</summary>
    public double? ResultTimeoutHours { get; init; }

    /// <summary>How often the agent reports that it is there.</summary>
    public int? HeartbeatSeconds { get; init; }
}
