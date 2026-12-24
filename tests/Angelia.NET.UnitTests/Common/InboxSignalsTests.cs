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
        Assert.True(signals.TryGetCurrentSignal(address, out var sleepsOn));
        signals.Notify(new InboxAddress("subject-b", "inbox"));
        signals.Notify(new InboxAddress(null, "inbox"));
        signals.Notify(new InboxAddress("subject-a", "other"));

        // The signal the wait took before its read is checked directly: a wrong wake-up would have completed it,
        // whatever the scheduler did with the waiter since.
        Assert.False(sleepsOn.IsCompleted);
        Assert.True(signals.TryGetCurrentSignal(address, out var stillOn));
        Assert.Same(sleepsOn, stillOn);

        signals.Notify(address);

        Assert.Same(One, await wait.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(2, Volatile.Read(ref reads));
    }

    [Fact]
    public async Task A_key_is_held_while_a_wait_runs_and_released_when_its_last_wait_ends()
    {
        var signals = new InboxSignals();
        var address = new InboxAddress(null, "inbox");
        ValueTask<IReadOnlyList<DirectMessage>> Empty(CancellationToken _) => ValueTask.FromResult<IReadOnlyList<DirectMessage>>([]);
        using var cancel = new CancellationTokenSource();

        var timesOut = signals.WaitAsync(address, Empty, TimeSpan.FromMilliseconds(100), CancellationToken.None).AsTask();
        var cancelled = signals.WaitAsync(address, Empty, TimeSpan.FromSeconds(10), cancel.Token).AsTask();
        Assert.Equal(1, signals.Count);

        Assert.Empty(await timesOut);
        Assert.Equal(1, signals.Count);
        Assert.True(signals.TryGetCurrentSignal(address, out _));

        await cancel.CancelAsync();
        Assert.Empty(await cancelled);
        Assert.Equal(0, signals.Count);
        Assert.False(signals.TryGetCurrentSignal(address, out _));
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

    [Fact]
    public async Task A_read_that_returns_items_after_the_deadline_still_ends_the_wait_with_nothing()
    {
        var signals = new InboxSignals();
        async ValueTask<IReadOnlyList<DirectMessage>> IgnoresTheToken(CancellationToken _)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(400), CancellationToken.None);
            return One;
        }

        var result = await signals.WaitAsync(new InboxAddress(null, "inbox"), IgnoresTheToken, TimeSpan.FromMilliseconds(100), CancellationToken.None)
            .AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(result);
        Assert.Equal(0, signals.Count);
    }

    [Fact]
    public async Task A_send_during_a_read_that_ends_after_the_deadline_does_not_start_another_read()
    {
        var signals = new InboxSignals();
        var address = new InboxAddress(null, "inbox");
        var reads = 0;
        async ValueTask<IReadOnlyList<DirectMessage>> NotifiesThenEndsLate(CancellationToken _)
        {
            Interlocked.Increment(ref reads);
            signals.Notify(address);
            await Task.Delay(TimeSpan.FromMilliseconds(400), CancellationToken.None);
            return [];
        }

        var result = await signals.WaitAsync(address, NotifiesThenEndsLate, TimeSpan.FromMilliseconds(100), CancellationToken.None)
            .AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(result);
        Assert.Equal(1, Volatile.Read(ref reads));
    }
}
