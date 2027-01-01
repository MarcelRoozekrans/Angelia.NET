using System.Security.Cryptography;

namespace Angelia.NET.Workers;

/// <summary>
/// The checks that a hub waits for now. They are in memory: a check is of no use once its call has ended, and the Specs
/// run one server instance.
/// </summary>
public sealed class Checks
{
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    /// <summary>How many checks are held now: one per call that waits.</summary>
    internal int Count
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>Adds a check for <paramref name="machine"/>. The caller waits for the answer, and then calls <see cref="Close"/>.</summary>
    public (string Id, Task<IReadOnlyList<CheckPoint>> Answer) Open(string machine, string folder, IReadOnlyList<string> tools)
    {
        var order = new CheckOrder(RandomNumberGenerator.GetHexString(16, lowercase: true), folder, tools);
        var entry = new Entry(machine, order);
        lock (_lock)
        {
            _entries.Add(order.Id, entry);
        }

        return (order.Id, entry.Answer.Task);
    }

    /// <summary>Whether there is a check that the agent on <paramref name="machine"/> has not taken.</summary>
    public bool HasOpen(string machine)
    {
        lock (_lock)
        {
            return _entries.Values.Any(e => e.IsOpenFor(machine));
        }
    }

    /// <summary>Hands the open checks of <paramref name="machine"/> out, each of them once.</summary>
    public IReadOnlyList<CheckOrder> Take(string machine)
    {
        lock (_lock)
        {
            var taken = _entries.Values.Where(e => e.IsOpenFor(machine)).ToArray();
            foreach (var entry in taken)
            {
                entry.Taken = true;
            }

            return [.. taken.Select(static e => e.Order)];
        }
    }

    /// <summary>Gives the answer of <paramref name="machine"/> to the call that waits. False when that machine has no such check, or answered it before.</summary>
    public bool Answer(string machine, string id, IReadOnlyList<CheckPoint> points)
    {
        lock (_lock)
        {
            return _entries.TryGetValue(id, out var entry)
                && entry.Taken
                && string.Equals(entry.Machine, machine, StringComparison.Ordinal)
                && entry.Answer.TrySetResult(points);
        }
    }

    /// <summary>Forgets a check that nobody waits for any more.</summary>
    public void Close(string id)
    {
        lock (_lock)
        {
            _entries.Remove(id);
        }
    }

    private sealed class Entry(string machine, CheckOrder order)
    {
        public string Machine => machine;

        public CheckOrder Order => order;

        public bool Taken { get; set; }

        public TaskCompletionSource<IReadOnlyList<CheckPoint>> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsOpenFor(string name) => !Taken && string.Equals(machine, name, StringComparison.Ordinal);
    }
}
