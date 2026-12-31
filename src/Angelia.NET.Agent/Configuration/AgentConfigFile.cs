using System.Globalization;
using System.Text.Json;
using ZeroAlloc.Results;

namespace Angelia.NET.Agent.Configuration;

/// <summary>
/// Reads the config of the agent and checks every setting. The config is what limits a hub on this machine, so the
/// agent does not start with one that is not complete (fail closed, product-line ADR-231). An error names the setting,
/// and never the worker key.
/// </summary>
internal static class AgentConfigFile
{
    /// <summary>The environment variable that holds the worker key. It goes before the settings in the file.</summary>
    public const string KeyVariable = "ANGELIA_WORKER_KEY";

    public const double DefaultResultTimeoutHours = 24;

    public const int DefaultHeartbeatSeconds = 15;

    private const int MaxHeartbeatSeconds = 300;

    private const int MaxMaxSessions = 100;

    /// <summary>A year: long enough for "never", and small enough for a timer.</summary>
    private const double MaxResultTimeoutHours = 24 * 365;

    /// <summary>What the server takes.</summary>
    private const int MaxFolders = 100;

    private const int MaxNameLength = 64;

    /// <summary>The modes that <c>claude --permission-mode</c> takes.</summary>
    private static readonly string[] PermissionModes = ["acceptEdits", "auto", "bypassPermissions", "dontAsk", "manual", "plan"];

    /// <summary><c>angelia-agent/config.json</c> in the user's config folder.</summary>
    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "angelia-agent", "config.json");

    public static Result<AgentSettings, string> Load(string path, Func<string, string?> environment)
    {
        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Result<AgentSettings, string>.Failure($"The config file {path} cannot be read: {e.Message}");
        }

        AgentConfig? config;
        try
        {
            config = JsonSerializer.Deserialize(json, AgentConfigJsonContext.Default.AgentConfig);
        }
        catch (JsonException e)
        {
            // Only the place: the message can quote the file, and the key may be in it.
            return Result<AgentSettings, string>.Failure(string.Create(
                CultureInfo.InvariantCulture,
                $"The config file {path} is not valid at {e.Path ?? "$"}, line {(e.LineNumber ?? 0) + 1}: it is not JSON, a value has the wrong type, or the setting does not exist."));
        }

        return config is null
            ? Result<AgentSettings, string>.Failure($"The config file {path} is empty.")
            : Check(config, Path.GetDirectoryName(Path.GetFullPath(path))!, environment);
    }

    private static Result<AgentSettings, string> Check(AgentConfig config, string folder, Func<string, string?> environment)
    {
        var errors = new List<string>();
        var server = Server(config.Server, errors);
        var key = Key(config, folder, environment, errors);
        var folders = Folders(config.Folders, errors);
        if (config.Machine is null || !IsName(config.Machine))
        {
            errors.Add("'machine' must be this machine's name in the server's configuration.");
        }

        if (config.Claude is null || !Path.IsPathFullyQualified(config.Claude) || !IsExecutable(config.Claude))
        {
            errors.Add("'claude' must be the full path of the claude command, and that file must exist and be executable.");
        }

        if (!PermissionModes.Contains(config.PermissionMode, StringComparer.Ordinal))
        {
            errors.Add($"'permission_mode' must be one of {string.Join(", ", PermissionModes)}.");
        }

        if (config.MaxSessions is not (>= 1 and <= MaxMaxSessions))
        {
            errors.Add($"'max_sessions' must be from 1 to {MaxMaxSessions}.");
        }

        var resultTimeout = config.ResultTimeoutHours ?? DefaultResultTimeoutHours;
        if (resultTimeout is not (> 0 and <= MaxResultTimeoutHours))
        {
            errors.Add($"'result_timeout_hours' must be above 0 and at most {MaxResultTimeoutHours}.");
        }

        var heartbeat = config.HeartbeatSeconds ?? DefaultHeartbeatSeconds;
        if (heartbeat is not (>= 1 and <= MaxHeartbeatSeconds))
        {
            errors.Add($"'heartbeat_seconds' must be from 1 to {MaxHeartbeatSeconds}.");
        }

        return errors.Count > 0
            ? Result<AgentSettings, string>.Failure(string.Join(' ', errors))
            : Result<AgentSettings, string>.Success(new AgentSettings(
                server!,
                config.Machine!,
                key!,
                config.Claude!,
                config.PermissionMode!,
                config.MaxSessions!.Value,
                folders,
                TimeSpan.FromHours(resultTimeout),
                TimeSpan.FromSeconds(heartbeat)));
    }

    /// <summary>The key goes over this connection, so it is https, or it does not leave the machine.</summary>
    private static Uri? Server(string? value, List<string> errors)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)
                || (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal) && uri.IsLoopback))
            && uri.UserInfo.Length == 0
            && string.Equals(uri.PathAndQuery, "/", StringComparison.Ordinal)
            && uri.Fragment.Length == 0)
        {
            return uri;
        }

        errors.Add("'server' must be the https address of the Angelia.NET server without a path, or an http address on this machine.");
        return null;
    }

    private static WorkerKey? Key(AgentConfig config, string folder, Func<string, string?> environment, List<string> errors)
    {
        var key = environment(KeyVariable);
        if (string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(config.WorkerKeyFile))
        {
            try
            {
                key = File.ReadAllText(Path.Combine(folder, config.WorkerKeyFile));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                errors.Add($"The file in 'worker_key_file' cannot be read: {e.Message}");
                return null;
            }
        }
        else if (string.IsNullOrWhiteSpace(key))
        {
            key = config.WorkerKey;
        }

        key = key?.Trim();
        if (string.IsNullOrEmpty(key))
        {
            errors.Add($"There is no worker key. Set 'worker_key_file', the environment variable {KeyVariable} or 'worker_key'.");
            return null;
        }

        // Anything else cannot be sent in a header, and the error for that would quote the key.
        if (!key.All(c => c is > ' ' and <= '~'))
        {
            errors.Add("The worker key holds a character that is not visible ASCII.");
            return null;
        }

        return new WorkerKey(key);
    }

    private static Dictionary<string, string> Folders(Dictionary<string, string?>? configured, List<string> errors)
    {
        var folders = new Dictionary<string, string>(StringComparer.Ordinal);
        if (configured is null or { Count: 0 })
        {
            errors.Add("'folders' must hold at least one folder: a short key and its full path.");
            return folders;
        }

        if (configured.Count > MaxFolders)
        {
            errors.Add($"'folders' must hold at most {MaxFolders} folders.");
        }

        foreach (var (key, path) in configured)
        {
            if (!IsName(key))
            {
                errors.Add($"The key '{key}' in 'folders' must be 1 to {MaxNameLength} letters, digits, '-', '_' or '.', starting with a letter or digit.");
            }
            else if (path is null || !Path.IsPathFullyQualified(path) || !Directory.Exists(path))
            {
                errors.Add($"The folder '{key}' in 'folders' must be the full path of a folder that exists.");
            }
            else
            {
                folders.Add(key, Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
            }
        }

        return folders;
    }

    /// <summary>The rule of the server for the name of a machine and the key of a folder.</summary>
    private static bool IsName(string value) =>
        value.Length is > 0 and <= MaxNameLength
        && char.IsAsciiLetterOrDigit(value[0])
        && value.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    /// <summary>Executable for the user the agent runs as, which an execute bit of someone else does not make it.</summary>
    private static bool IsExecutable(string path) => File.Exists(path) && FileAccessCheck.CanExecute(path);
}
