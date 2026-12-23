using Angelia.NET.Common;
using Xunit;

namespace Angelia.NET.UnitTests.Common;

public sealed class InboxSignalsTests
{
    [Fact]
    public async Task A_send_wakes_only_the_inbox_of_its_own_subject_and_name()
    {
        var signals = new InboxSignals();
        var woken = 0;
        ValueTask<IReadOnlyList<DirectMessage>> Read(CancellationToken _) =>
            ValueTask.FromResult<IReadOnlyList<DirectMessage>>(Interlocked.Increment(ref woken) > 1
                ? [new DirectMessage(1, "a", "b", DateTimeOffset.UnixEpoch)]
                : []);
        var address = new InboxAddress("subject-a", "inbox");

        var wait = signals.WaitAsync(address, Read, TimeSpan.FromSeconds(10), CancellationToken.None).AsTask();
        await Task.Delay(200);
        signals.Notify(new InboxAddress("subject-b", "inbox"));
        signals.Notify(new InboxAddress(null, "inbox"));
        signals.Notify(new InboxAddress("subject-a", "other"));
        await Task.Delay(200);
        Assert.False(wait.IsCompleted);
        Assert.Equal(1, Volatile.Read(ref woken));

        signals.Notify(new InboxAddress("subject-a", "inbox"));

        Assert.Single(await wait.WaitAsync(TimeSpan.FromSeconds(5)));
    }
}
