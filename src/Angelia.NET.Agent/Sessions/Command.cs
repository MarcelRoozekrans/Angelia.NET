using System.ComponentModel;
using System.Diagnostics;
using Angelia.NET.Agent.Configuration;

namespace Angelia.NET.Agent.Sessions;

/// <summary>Runs a command that only tells something, without a shell and without anyone to answer it.</summary>
internal static class Command
{
    /// <summary>
    /// Runs <paramref name="file"/> in <paramref name="folder"/> and returns its exit code and its output, or null when it
    /// cannot be started. When <paramref name="ct"/> is cancelled the command is killed, with every process below it.
    /// </summary>
    /// <param name="file">The command: a full path, or a name on the PATH.</param>
    /// <param name="arguments">The arguments, one by one.</param>
    /// <param name="folder">The folder to run in.</param>
    /// <param name="environment">What differs from the environment of the agent; null takes a variable away.</param>
    /// <param name="ct">Ends the command.</param>
    public static async Task<(int Code, string Output)?> RunAsync(
        string file, IReadOnlyList<string> arguments, string folder, IReadOnlyDictionary<string, string?> environment, CancellationToken ct)
    {
        var start = new ProcessStartInfo(file, arguments)
        {
            UseShellExecute = false,
            WorkingDirectory = folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment.Remove(AgentConfigFile.KeyVariable);
        start.Environment.Remove("TMUX");
        start.Environment["PWD"] = folder;
        foreach (var (name, value) in environment)
        {
            if (value is null)
            {
                start.Environment.Remove(name);
            }
            else
            {
                start.Environment[name] = value;
            }
        }

        ct.ThrowIfCancellationRequested();
        Process process;
        try
        {
            process = Process.Start(start)!;
        }
        catch (Win32Exception)
        {
            return null;
        }

        using (process)
        {
            try
            {
                process.StandardInput.Close();
                _ = DrainAsync(process.StandardError);
                var output = await process.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
                return (process.ExitCode, output);
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
        }
    }

    /// <summary>
    /// Reads what the command says about errors, so that it does not block on it. Nobody waits for the end: a process that
    /// stays behind, such as a shared connection of ssh, can keep it open.
    /// </summary>
    private static async Task DrainAsync(StreamReader error)
    {
        try
        {
            var buffer = new char[1024];
            while (await error.ReadAsync(buffer).ConfigureAwait(false) > 0)
            {
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The command has ended, and its streams with it.
        }
    }
}
