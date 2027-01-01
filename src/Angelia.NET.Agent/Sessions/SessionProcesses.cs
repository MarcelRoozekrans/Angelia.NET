using System.Globalization;
using System.Text;

namespace Angelia.NET.Agent.Sessions;

/// <summary>
/// Finds and ends the processes of a session. They carry <see cref="Variable"/> with the id of the session in their
/// environment, also one that was detached and has another parent, group and terminal. A process that the agent did not
/// start does not have it, so it cannot be ended here. One that cleared its environment is found by the
/// <see cref="Launcher"/>, the parent of the session, which ends what is left once <c>claude</c> has ended.
/// </summary>
internal static class SessionProcesses
{
    public const string Variable = "ANGELIA_AGENT_SESSION";

    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(100);

    /// <summary>Whether <paramref name="pid"/> is a process of the session, and not one that got the same number later.</summary>
    public static bool IsAlive(int pid, string id)
    {
        try
        {
            var entry = Encoding.UTF8.GetBytes($"{Variable}={id}");
            var environment = Environ(pid).AsSpan();
            foreach (var range in environment.Split((byte)0))
            {
                if (environment[range].SequenceEqual(entry))
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It ended, or it belongs to someone else.
            return false;
        }
    }

    /// <summary>
    /// Waits until a process that tmux just made carries the id. tmux names its process before that has become the
    /// launcher, and a stop at that moment would not find it. False when it is gone.
    /// </summary>
    public static async Task<bool> WaitUntilMarkedAsync(int pid, string id, CancellationToken ct)
    {
        while (!IsAlive(pid, id))
        {
            if (!Directory.Exists(PathOf(pid)))
            {
                return false;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(5), ct).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// Asks every process of the session to end, and ends those that do not. It waits for <paramref name="launcher"/>, the
    /// parent of the session, which ends by itself after the last of them. False when a process is still there.
    /// </summary>
    public static async Task<bool> EndAsync(string id, int launcher, CancellationToken ct)
    {
        foreach (var signal in (int[])[Native.SigTerm, Native.SigKill])
        {
            var signalled = new HashSet<int>();
            var quiet = 0;
            for (var waited = TimeSpan.Zero; waited < Grace; waited += Poll)
            {
                var left = Find(id);

                // Twice, because a process that starts another and ends can slip through one look.
                quiet = left.Count == 0 ? quiet + 1 : 0;
                if (quiet == 2)
                {
                    return true;
                }

                // A process can start another while it ends, so each round also takes the new ones.
                foreach (var pid in left.Where(pid => pid != launcher && signalled.Add(pid)))
                {
                    _ = Native.Kill(pid, signal);
                }

                await Task.Delay(Poll, ct).ConfigureAwait(false);
            }
        }

        return Find(id).Count == 0;
    }

    /// <summary>The processes whose parent is <paramref name="parent"/>.</summary>
    public static IReadOnlyList<int> ChildrenOf(int parent) => [.. All().Where(pid => IsChildOf(pid, parent))];

    /// <summary>
    /// The environment of a process. It reads as empty for a moment while the process becomes another program, so an
    /// empty one is read again, unless the process has ended and only waits to be cleaned up.
    /// </summary>
    private static byte[] Environ(int pid)
    {
        for (var attempt = 0; ; attempt++)
        {
            var environment = File.ReadAllBytes(PathOf(pid) + "/environ");
            if (environment.Length > 0 || attempt == 20 || IsZombie(pid))
            {
                return environment;
            }

            Thread.Sleep(1);
        }
    }

    private static bool IsZombie(int pid) => Stat(pid).State is 'Z' or 'X';

    private static (char State, int Parent) Stat(int pid)
    {
        // "<pid> (<name>) <state> <parent> ...", where the name can hold anything, also a bracket.
        var stat = File.ReadAllText(PathOf(pid) + "/stat");
        var fields = stat[(stat.LastIndexOf(')') + 2)..].Split(' ', 3);
        return (fields[0][0], int.Parse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture));
    }

    private static bool IsChildOf(int pid, int parent)
    {
        try
        {
            return Stat(pid).Parent == parent;
        }
        catch (IOException)
        {
            // It just ended.
            return false;
        }
    }

    private static string PathOf(int pid) => string.Create(CultureInfo.InvariantCulture, $"/proc/{pid}");

    private static List<int> Find(string id) => [.. All().Where(pid => IsAlive(pid, id))];

    private static IEnumerable<int> All()
    {
        foreach (var folder in Directory.EnumerateDirectories("/proc"))
        {
            if (int.TryParse(Path.GetFileName(folder.AsSpan()), NumberStyles.None, CultureInfo.InvariantCulture, out var pid)
                && pid != Environment.ProcessId)
            {
                yield return pid;
            }
        }
    }
}
