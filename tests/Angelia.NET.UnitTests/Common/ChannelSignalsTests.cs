using System.Diagnostics;
using Angelia.NET.Common;
using Xunit;

namespace Angelia.NET.UnitTests.Common;

public sealed class ChannelSignalsTests
{
    private static readonly Message[] One = [new Message(1, "c", "a", "b", DateTimeOffset.UnixEpoch)];

    [Fact]
    public async Task Returns_at_once_when_the_first_check_finds_messages()
    {
        var signals = new ChannelSignals();
        var watch = Stopwatch.StartNew();

        var result = await signals.WaitAsync("c", _ => ValueTask.FromResult<IReadOnlyList<Message>>(One), TimeSpan.FromSeconds(10), CancellationToken.None);

        Assert.Same(One, result);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Returns_an_empty_list_when_the_timeout_runs_out()
    {
        var signals = new ChannelSignals();
        var watch = Stopwatch.StartNew();

        var result = await signals.WaitAsync("c", _ => ValueTask.FromResult<IReadOnlyList<Message>>([]), TimeSpan.FromMilliseconds(300), CancellationToken.None);

        Assert.Empty(result);
        Assert.InRange(watch.Elapsed, TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_post_between_the_check_and_the_sleep_is_not_missed()
    {
        // The first check finds nothing, and the post commits and signals right after it, before
        // the wait goes to sleep. A wait that registered only before sleeping would miss that
        // signal and sleep through the whole timeout.
        var signals = new ChannelSignals();
        var checks = 0;
        ValueTask<IReadOnlyList<Message>> Read(CancellationToken _)
        {
            if (Interlocked.Increment(ref checks) == 1)
            {
                signals.Notify("c");
                return ValueTask.FromResult<IReadOnlyList<Message>>([]);
            }

            return ValueTask.FromResult<IReadOnlyList<Message>>(One);
        }

        var watch = Stopwatch.StartNew();
        var result = await signals.WaitAsync("c", Read, TimeSpan.FromSeconds(10), CancellationToken.None);

        Assert.Same(One, result);
        Assert.Equal(2, checks);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"The wait took {watch.Elapsed}.");
    }

    [Fact]
    public async Task A_signal_on_another_channel_does_not_wake_the_wait()
    {
        var signals = new ChannelSignals();
        var checks = 0;

        var wait = signals.WaitAsync(
            "c",
            _ => { Interlocked.Increment(ref checks); return ValueTask.FromResult<IReadOnlyList<Message>>([]); },
            TimeSpan.FromMilliseconds(500),
            CancellationToken.None).AsTask();
        await Task.Delay(100);
        signals.Notify("other");
        await wait;

        Assert.Equal(1, checks);
    }

    [Fact]
    public async Task Cancelling_ends_the_wait_with_an_empty_list()
    {
        var signals = new ChannelSignals();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        var watch = Stopwatch.StartNew();

        var result = await signals.WaitAsync("c", _ => ValueTask.FromResult<IReadOnlyList<Message>>([]), TimeSpan.FromSeconds(30), cts.Token);

        Assert.Empty(result);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
    }
}
