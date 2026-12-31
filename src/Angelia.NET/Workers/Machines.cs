using System.Collections.Concurrent;
using Angelia.NET.Security;

namespace Angelia.NET.Workers;

/// <summary>
/// What each configured machine last reported and when. It is kept in memory: after a restart of the
/// server every machine is offline until its next heartbeat, which is at most one interval away, and
/// the Specs run one server instance.
/// </summary>
public sealed class Machines(WorkerKeys keys, TimeProvider time)
{
    /// <summary>A machine is offline when no heartbeat arrived for this many of its intervals.</summary>
    public const int MissedHeartbeats = 3;

    private readonly ConcurrentDictionary<string, Report> _reports = new(StringComparer.Ordinal);

    /// <summary>Every configured machine, in the order of the configuration.</summary>
    public IReadOnlyList<Machine> All => [.. keys.Machines.Select(Describe)];

    /// <summary>The configured machine <paramref name="name"/>, or null when there is none.</summary>
    public Machine? Find(string name) =>
        keys.Machines.Contains(name, StringComparer.Ordinal) ? Describe(name) : null;

    /// <summary>Records a heartbeat of <paramref name="name"/>, which replaces what it reported before.</summary>
    public void Beat(string name, IReadOnlyList<string> folders, int maxSessions, TimeSpan interval) =>
        _reports[name] = new Report([.. folders], maxSessions, interval, time.GetTimestamp());

    private Machine Describe(string name) =>
        _reports.TryGetValue(name, out var report)
            ? new Machine(name, time.GetElapsedTime(report.At) < report.Interval * MissedHeartbeats, report.Folders, report.MaxSessions)
            : new Machine(name, Online: false, [], MaxSessions: 0);

    private sealed record Report(string[] Folders, int MaxSessions, TimeSpan Interval, long At);
}
