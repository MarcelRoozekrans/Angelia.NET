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

    /// <summary>
    /// The id and the process of every session in the agent's tmux server. When someone split a window, the first pane is
    /// the one that the agent made.
    /// </summary>
    public async Task<IReadOnlyList<(string Id, int Pid)>> ListAsync(CancellationToken ct)
    {
        string[] question = ["list-panes", "-a", "-F", "#{session_name} #{pane_pid}"];
        var (code, output, error) = await RunAsync(question, ct).ConfigureAwait(false);
        for (var again = 0; again < 3 && code != 0 && error.Contains("server exited unexpectedly", StringComparison.Ordinal); again++)
        {
            // It ended while it was asked. That says nothing about its sessions, and the next answer does.
            (code, output, error) = await RunAsync(question, ct).ConfigureAwait(false);
        }

        if (code != 0)
        {
            // A server whose last session just ended is still there for a moment, and then has no current target. Anything
            // else must not be taken for "no sessions": the server would then hear that they all stopped.
            return error.Contains("no server running", StringComparison.Ordinal)
                || error.Contains("No such file or directory", StringComparison.Ordinal)
                || error.Contains("no current target", StringComparison.Ordinal)
                ? []
                : throw new InvalidOperationException("tmux cannot list the sessions: " + error);
        }

        return
        [
            .. output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(static line => line.Split(' '))
                .Where(static parts => parts.Length == 2)
                .DistinctBy(static parts => parts[0], StringComparer.Ordinal)
                .Select(static parts => (parts[0], int.Parse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture))),
        ];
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

    /// <summary>The <c>claude</c> of a session, or null while the launcher has not started it.</summary>
    public ClaudeProcess? Claude(string id)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(PathOf(id) + Launcher.ProcessSuffix), LaunchFileJsonContext.Default.ClaudeProcess);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Closes the window of a session, when it is still there.</summary>
    public Task CloseAsync(string id, CancellationToken ct) => RunAsync(["kill-session", "-t", "=" + id], ct);

    private string PathOf(string id) => Path.Combine(paths.State, id + ".launch");

    private string Write(string id, LaunchFile launch)
    {
        paths.CreateState();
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
