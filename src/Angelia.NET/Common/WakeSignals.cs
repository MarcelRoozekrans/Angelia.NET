using System.Diagnostics.CodeAnalysis;

namespace Angelia.NET.Common;

/// <summary>
/// In-process wake-ups per key: a writer calls <see cref="Notify"/> after its insert commits, and
/// a reader sleeps in <see cref="WaitAsync"/> until then. One signal per key wakes every waiter on
/// it, which is fine at this scale. A key is held only while a wait on it runs, so keys that are
/// waited on once and never written to do not pile up. Wake-ups do not cross server instances;
/// the Specs run one.
/// </summary>
public abstract class WakeSignals<TKey>(IEqualityComparer<TKey> comparer)
    where TKey : notnull
{
    private readonly Dictionary<TKey, Entry> _entries = new(comparer);
    private readonly Lock _lock = new();

    /// <summary>How many keys are held now: one per key with a running wait.</summary>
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

    /// <summary>Wakes every wait on <paramref name="key"/>.</summary>
    public void Notify(TKey key)
    {
        lock (_lock)
        {
            if (_entries.TryGetValue(key, out var entry))
            {
                entry.Signal.TrySetResult();
                entry.Signal = NewSignal();
            }
        }
    }

    /// <summary>
    /// Runs <paramref name="read"/> until it returns items, sleeping on the key's signal in
    /// between, and returns an empty list when <paramref name="timeout"/> runs out or
    /// <paramref name="cancellationToken"/> is cancelled, for example by a client that disconnects.
    /// A read still running when the time runs out is cancelled too.
    /// </summary>
    public async ValueTask<IReadOnlyList<T>> WaitAsync<T>(
        TKey key,
        Func<CancellationToken, ValueTask<IReadOnlyList<T>>> read,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        var entry = Enter(key);
        try
        {
            while (true)
            {
                deadline.Token.ThrowIfCancellationRequested();

                // Take the signal before the check, so a write that commits after the check and
                // before the sleep completes this signal and the sleep returns at once.
                Task signal;
                lock (_lock)
                {
                    signal = entry.Signal.Task;
                }

                var items = await read(deadline.Token).ConfigureAwait(false);

                // A read that finished after the deadline fired ends the wait with nothing; the items stay where they
                // were for the next call. Checked here and at the top of the loop, because a sleep on a signal that
                // already fired returns without looking at the deadline.
                deadline.Token.ThrowIfCancellationRequested();
                if (items.Count > 0)
                {
                    return items;
                }

                await signal.WaitAsync(deadline.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            // The timeout ran out or the caller went away: both end the wait with nothing.
            return [];
        }
        finally
        {
            Leave(key, entry);
        }
    }

    /// <summary>The signal a wait on <paramref name="key"/> sleeps on now; false when no wait holds the key. For tests.</summary>
    internal bool TryGetCurrentSignal(TKey key, [NotNullWhen(true)] out Task? signal)
    {
        lock (_lock)
        {
            signal = _entries.TryGetValue(key, out var entry) ? entry.Signal.Task : null;
            return signal is not null;
        }
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Entry Enter(TKey key)
    {
        lock (_lock)
        {
            if (!_entries.TryGetValue(key, out var entry))
            {
                entry = new Entry();
                _entries.Add(key, entry);
            }

            entry.Waiters++;
            return entry;
        }
    }

    private void Leave(TKey key, Entry entry)
    {
        lock (_lock)
        {
            if (--entry.Waiters == 0)
            {
                _entries.Remove(key);
            }
        }
    }

    private sealed class Entry
    {
        public TaskCompletionSource Signal { get; set; } = NewSignal();

        public int Waiters { get; set; }
    }
}
