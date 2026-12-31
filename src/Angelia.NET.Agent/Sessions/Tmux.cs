using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Angelia.NET.Agent.Configuration;
using ZeroAlloc.Results;

namespace Angelia.NET.Agent.Sessions;

/// <summary>
/// The agent's own tmux server, on a socket of its own and without the user's tmux config. Each session is a tmux
/// session with one window and carries the id as its name. Nothing that a hub wrote is ever an argument here.
/// </summary>
internal sealed class Tmux(AgentPaths paths)
{
    private const string Command = "tmux";
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>Whether there is a <c>tmux</c> on the PATH.</summary>
    public static bool IsInstalled(string? path) =>
        (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Any(static f => File.Exists(Path.Combine(f, Command)));

    /// <summary>Starts <paramref name="launch"/> in a window of its own and returns the process id of its launcher, or why that failed.</summary>
    public async Task<Result<int, string>> StartAsync(string id, LaunchFile launch, CancellationToken ct)
    {
        var file = Write(id, launch);

        // The size is what a session draws on until someone attaches.
        var (code, output, error) = await RunAsync(
            [
                "new-session", "-d", "-P", "-F", "#{pane_pid}", "-x", "200", "-y", "50", "-s", id,
                "-e", $"{SessionProcesses.Variable}={id}",
                "--", paths.Launcher, Launcher.Verb, file,
            ],
            ct).ConfigureAwait(false);
        if (code == 0 && int.TryParse(output, NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
        {
            return Result<int, string>.Success(pid);
        }

        File.Delete(file);
        return Result<int, string>.Failure(error.Length > 0 ? error : "tmux gave no process id.");
    }

    /// <summary>Why the launcher could not start <c>claude</c>, or null when it did.</summary>
    public string? TakeLaunchError(string id)
    {
        var path = PathOf(id) + Launcher.ErrorSuffix;
        if (!File.Exists(path))
        {
            return null;
        }

        var error = File.ReadAllText(path);
        File.Delete(path);
        return error;
    }

    /// <summary>The process id of <c>claude</c>, or 0 while the launcher has not started it.</summary>
    public int ClaudePid(string id)
    {
        try
        {
            return int.TryParse(File.ReadAllText(PathOf(id) + Launcher.PidSuffix), NumberStyles.None, CultureInfo.InvariantCulture, out var pid) ? pid : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    /// <summary>Closes the window of a session, when it is still there.</summary>
    public Task CloseAsync(string id, CancellationToken ct) => RunAsync(["kill-session", "-t", "=" + id], ct);

    private string PathOf(string id) => Path.Combine(paths.State, id + ".launch");

    private string Write(string id, LaunchFile launch)
    {
        Directory.CreateDirectory(paths.State, OwnerOnly | UnixFileMode.UserExecute);
        var path = PathOf(id);
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, UnixCreateMode = OwnerOnly };
        using var stream = new FileStream(path, options);
        JsonSerializer.Serialize(stream, launch, LaunchFileJsonContext.Default.LaunchFile);
        return path;
    }

    private async Task<(int Code, string Output, string Error)> RunAsync(string[] arguments, CancellationToken ct)
    {
        var start = new ProcessStartInfo(Command, ["-S", paths.TmuxSocket, "-f", "/dev/null", .. arguments])
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        // The first call starts the tmux server, which hands its environment to every session.
        start.Environment.Remove(AgentConfigFile.KeyVariable);
        start.Environment.Remove("TMUX");
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var error = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        return (process.ExitCode, (await output.ConfigureAwait(false)).Trim(), (await error.ConfigureAwait(false)).Trim());
    }
}
