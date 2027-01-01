using System.Collections;
using System.Runtime.InteropServices;
using System.Text.Json;
using Angelia.NET.Agent.Configuration;

namespace Angelia.NET.Agent.Sessions;

/// <summary>
/// The agent's binary as tmux starts it, with <c>launch</c> and the path of a <see cref="LaunchFile"/>. It starts
/// <c>claude</c> without a shell, and stays as its parent until every process of the session has ended. tmux only sees the
/// path, because it reads some text in its arguments as commands of its own; see docs/agent-notes.md.
/// </summary>
internal static class Launcher
{
    public const string Verb = "launch";

    /// <summary>What comes behind the path of the launch file for the file that says why <c>claude</c> could not be started.</summary>
    public const string ErrorSuffix = ".error";

    /// <summary>What comes behind the path of the launch file for the file with the <see cref="ClaudeProcess"/>.</summary>
    public const string ProcessSuffix = ".process";

    /// <summary>What comes behind the path of the launch file for the file that is there when a process of the session could not be ended.</summary>
    public const string LeftSuffix = ".left";

    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(5);

    public static int Run(string path)
    {
        LaunchFile launch;
        using (var file = File.OpenRead(path))
        {
            launch = JsonSerializer.Deserialize(file, LaunchFileJsonContext.Default.LaunchFile)!;
        }

        File.Delete(path);
        Environment.CurrentDirectory = launch.Folder;
        var environment = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
            .Where(static v => v.Key is not "PWD" and not "OLDPWD" and not AgentPaths.ClaudeConfigDirVariable)
            .Select(static v => $"{v.Key}={v.Value}")
            .Append("PWD=" + launch.Folder)
            .Concat(launch.ClaudeConfigDir is { } config ? [$"{AgentPaths.ClaudeConfigDirVariable}={config}"] : []);

        // From here on a process of the session whose own parent ends becomes a child of this one, whatever it did to
        // its environment, group or terminal.
        Native.BecomeSubreaper();
        var (claude, error) = Native.Spawn(launch.Command, launch.Arguments, environment);
        if (error is not null)
        {
            // The window closes with this process, so what is written in it would be lost.
            File.WriteAllText(path + ErrorSuffix, error);
            return 1;
        }

        Native.IgnoreKeys();
        var ended = false;

        // The window closing reaches only this process, so it has to pass that on. It stays itself, to end the rest.
        void End(PosixSignalContext signal)
        {
            signal.Cancel = true;
            foreach (var number in (int[])[Native.SigTerm, Native.SigKill])
            {
                if (!Volatile.Read(ref ended))
                {
                    _ = Native.Kill(claude, number);
                    Thread.Sleep(Grace);
                }
            }
        }

        using var hangUp = PosixSignalRegistration.Create(PosixSignal.SIGHUP, End);
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, End);
        // Moved into place, so the agent never reads half of it.
        File.WriteAllBytes(path + ProcessSuffix + ".new", JsonSerializer.SerializeToUtf8Bytes(new ClaudeProcess(claude, launch.ClaudeFolder), LaunchFileJsonContext.Default.ClaudeProcess));
        File.Move(path + ProcessSuffix + ".new", path + ProcessSuffix, overwrite: true);

        // Everything that ends below this process is cleaned up here, as init would do it.
        while (Native.WaitForChild(block: true) is var child && child != claude && child > 0)
        {
        }

        Volatile.Write(ref ended, true);

        EndChildren(path);
        File.Delete(path + ProcessSuffix);
        return 0;
    }

    /// <summary>
    /// Ends what is left after <c>claude</c>. When a child ends, its own children come here, so this goes on until there
    /// are none. One that cannot be ended, because it runs as another user, is left. The agent
    /// cannot see it, so a file says that there is one.
    /// </summary>
    private static void EndChildren(string path)
    {
        foreach (var signal in (int[])[Native.SigTerm, Native.SigKill])
        {
            var signalled = new HashSet<int>();
            var until = Environment.TickCount64 + (long)Grace.TotalMilliseconds;
            while (Environment.TickCount64 < until)
            {
                switch (Native.WaitForChild(block: false))
                {
                    case < 0:
                        return;
                    case > 0:
                        continue;
                }

                foreach (var pid in SessionProcesses.ChildrenOf(Environment.ProcessId).Where(signalled.Add))
                {
                    _ = Native.Kill(pid, signal);
                }

                Thread.Sleep(20);
            }
        }

        if (Native.WaitForChild(block: false) >= 0)
        {
            File.WriteAllText(path + LeftSuffix, "");
        }
    }
}
