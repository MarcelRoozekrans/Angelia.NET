using System.Collections.Concurrent;

namespace Angelia.NET.Common;

/// <summary>
/// In-process wake-ups per key: a writer calls <see cref="Notify"/> after its insert commits, and
/// a reader sleeps in <see cref="WaitAsync"/> until then. One signal per key wakes every waiter on
/// it, which is fine at this scale. Wake-ups do not cross server instances; the Specs run one.
/// </summary>
public abstract class WakeSignals<TKey>(IEqualityComparer<TKey> comparer)
    where TKey : notnull
{
    private readonly ConcurrentDictionary<TKey, TaskCompletionSource> _signals = new(comparer);

    /// <summary>Wakes every wait on <paramref name="key"/>.</summary>
    public void Notify(TKey key)
    {
        if (_signals.TryRemove(key, out var signal))
        {
            signal.TrySetResult();
        }
    }

    /// <summary>
    /// Runs <paramref name="read"/> until it returns items, sleeping on the key's signal in
    /// between, and returns an empty list when <paramref name="timeout"/> runs out or
    /// <paramref name="cancellationToken"/> is cancelled, for example by a client that disconnects.
    /// </summary>
    public async ValueTask<IReadOnlyList<T>> WaitAsync<T>(
        TKey key,
        Func<CancellationToken, ValueTask<IReadOnlyList<T>>> read,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            while (true)
            {
                // Take the signal before the check, so a write that commits after the check and
                // before the sleep completes this signal and the sleep returns at once.
                var signal = _signals.GetOrAdd(key, static _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

                var items = await read(cancellationToken).ConfigureAwait(false);
                if (items.Count > 0)
                {
                    return items;
                }

                await signal.Task.WaitAsync(deadline.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            // The timeout ran out or the caller went away: both end the wait with nothing.
            return [];
        }
    }
}
