using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Angelia.NET.Agent.Configuration;

namespace Angelia.NET.Agent.Sessions;

/// <summary>Runs a command to its end, without a shell and without anyone to answer it.</summary>
internal static class Command
{
    /// <summary>
    /// How long what a command wrote is waited for once it has ended. A process that it left behind, such as a shared
    /// connection of ssh or something that a git hook started, can keep its output open.
    /// </summary>
    private static readonly TimeSpan Rest = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Runs <paramref name="file"/> in <paramref name="folder"/> and returns how it ended, or null when it
    /// cannot be started. When <paramref name="ct"/> is cancelled the command is killed, with every process below it.
    /// </summary>
    /// <param name="file">The command: a full path, or a name on the PATH.</param>
    /// <param name="arguments">The arguments, one by one.</param>
    /// <param name="folder">The folder to run in.</param>
    /// <param name="environment">What differs from the environment of the agent; null takes a variable away.</param>
    /// <param name="ct">Ends the command.</param>
    public static async Task<CommandResult?> RunAsync(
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
                var output = new StringBuilder();
                var error = new StringBuilder();
                var whole = ReadAsync(process.StandardOutput, output);
                var wholeError = ReadAsync(process.StandardError, error);
                var read = Task.WhenAll(whole, wholeError);
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
                await Task.WhenAny(read, Task.Delay(Rest, ct)).ConfigureAwait(false);

                // Asked before the output is taken: what comes in between may be missing in it.
                var (isWhole, isErrorWhole) = (await IsWholeAsync(whole).ConfigureAwait(false), await IsWholeAsync(wholeError).ConfigureAwait(false));
                return new CommandResult(process.ExitCode, Text(output), Text(error), isWhole, isErrorWhole);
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

    /// <summary>Whether a stream was read to its end by now.</summary>
    private static async Task<bool> IsWholeAsync(Task<bool> read) => read.IsCompletedSuccessfully && await read.ConfigureAwait(false);

    private static string Text(StringBuilder text)
    {
        lock (text)
        {
            return text.ToString();
        }
    }

    /// <summary>Reads to the end, and returns whether it got there.</summary>
    private static async Task<bool> ReadAsync(StreamReader stream, StringBuilder text)
    {
        try
        {
            var buffer = new char[4096];
            while (await stream.ReadAsync(buffer).ConfigureAwait(false) is > 0 and var count)
            {
                lock (text)
                {
                    text.Append(buffer, 0, count);
                }
            }

            return true;
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The command has ended or was killed, and its streams with it.
            return false;
        }
    }
}
