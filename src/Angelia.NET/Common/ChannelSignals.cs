using System.Collections.Concurrent;

namespace Angelia.NET.Common;

/// <summary>
/// In-process wake-ups per channel: <c>post</c> calls <see cref="Notify"/> after its insert
/// commits, and <c>wait</c> sleeps in <see cref="WaitAsync"/> until then. One signal per channel
/// wakes every waiter on it, which is fine at this scale. Wake-ups do not cross server
/// instances; the Spec runs one.
/// </summary>
public sealed class ChannelSignals
{
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _signals = new(StringComparer.Ordinal);

    /// <summary>Wakes every wait on <paramref name="channel"/>.</summary>
    public void Notify(string channel)
    {
        if (_signals.TryRemove(channel, out var signal))
        {
            signal.TrySetResult();
        }
    }

    /// <summary>
    /// Runs <paramref name="read"/> until it returns messages, sleeping on the channel's signal in
    /// between, and returns an empty list when <paramref name="timeout"/> runs out or
    /// <paramref name="cancellationToken"/> is cancelled, for example by a client that disconnects.
    /// </summary>
    public async ValueTask<IReadOnlyList<Message>> WaitAsync(
        string channel,
        Func<CancellationToken, ValueTask<IReadOnlyList<Message>>> read,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            while (true)
            {
                // Take the signal before the check, so a post that commits after the check and
                // before the sleep completes this signal and the sleep returns at once.
                var signal = _signals.GetOrAdd(channel, static _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

                var messages = await read(cancellationToken).ConfigureAwait(false);
                if (messages.Count > 0)
                {
                    return messages;
                }

                await signal.Task.WaitAsync(deadline.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            // The timeout ran out or the caller went away: both end the wait with no messages.
            return [];
        }
    }
}
