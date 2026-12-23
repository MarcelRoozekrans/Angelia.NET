using Angelia.NET.Common;
using Xunit;

namespace Angelia.NET.UnitTests.Common;

public sealed class InboxSignalsTests
{
    private static readonly DirectMessage[] One = [new DirectMessage(1, "a", "b", DateTimeOffset.UnixEpoch)];

    [Fact]
    public async Task A_send_wakes_only_the_inbox_of_its_own_subject_and_name()
    {
        var signals = new InboxSignals();
        var address = new InboxAddress("subject-a", "inbox");
        var reads = 0;
        var firstRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ValueTask<IReadOnlyList<DirectMessage>> Read(CancellationToken _)
        {
            if (Interlocked.Increment(ref reads) == 1)
            {
                firstRead.SetResult();
                return ValueTask.FromResult<IReadOnlyList<DirectMessage>>([]);
            }

            return ValueTask.FromResult<IReadOnlyList<DirectMessage>>(One);
        }

        var wait = signals.WaitAsync(address, Read, TimeSpan.FromSeconds(10), CancellationToken.None).AsTask();
        await firstRead.Task.WaitAsync(TimeSpan.FromSeconds(5));
        signals.Notify(new InboxAddress("subject-b", "inbox"));
        signals.Notify(new InboxAddress(null, "inbox"));
        signals.Notify(new InboxAddress("subject-a", "other"));

        // The signal the wait sleeps on is checked directly, so no scheduling delay can hide a wrong wake-up.
        Assert.True(signals.IsWaiting(address));

        signals.Notify(address);

        Assert.Same(One, await wait.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(2, Volatile.Read(ref reads));
    }

    [Fact]
    public async Task A_key_is_released_when_its_last_wait_ends()
    {
        var signals = new InboxSignals();
        var address = new InboxAddress(null, "inbox");
        ValueTask<IReadOnlyList<DirectMessage>> Empty(CancellationToken _) => ValueTask.FromResult<IReadOnlyList<DirectMessage>>([]);

        var first = signals.WaitAsync(address, Empty, TimeSpan.FromMilliseconds(100), CancellationToken.None).AsTask();
        var second = signals.WaitAsync(address, Empty, TimeSpan.FromSeconds(10), CancellationToken.None).AsTask();
        Assert.Equal(1, signals.Count);

        Assert.Empty(await first);
        Assert.Equal(1, signals.Count);
        Assert.True(signals.IsWaiting(address));

        signals.Notify(address);
        await Task.Delay(50);
        Assert.False(second.IsCompleted);
        Assert.True(signals.IsWaiting(address));

        using var cancel = new CancellationTokenSource();
        var third = signals.WaitAsync(address, Empty, TimeSpan.FromSeconds(10), cancel.Token).AsTask();
        await cancel.CancelAsync();
        Assert.Empty(await third);
        Assert.Equal(1, signals.Count);
    }

    [Fact]
    public async Task A_read_still_running_when_the_time_runs_out_is_cancelled()
    {
        var signals = new InboxSignals();
        async ValueTask<IReadOnlyList<DirectMessage>> Slow(CancellationToken token)
        {
            await Task.Delay(TimeSpan.FromSeconds(10), token);
            return One;
        }

        var result = await signals.WaitAsync(new InboxAddress(null, "inbox"), Slow, TimeSpan.FromMilliseconds(200), CancellationToken.None)
            .AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(result);
        Assert.Equal(0, signals.Count);
    }
}
