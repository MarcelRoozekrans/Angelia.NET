using Angelia.NET.Security;
using Xunit;

namespace Angelia.NET.UnitTests.Security;

public sealed class RefreshGateTests
{
    [Fact]
    public void Lets_one_caller_through_per_interval()
    {
        var time = new ManualTime();
        var gate = new RefreshGate(time, TimeSpan.FromMinutes(1));

        var first = gate.TryEnter();
        time.Advance(TimeSpan.FromSeconds(59));
        var tooSoon = gate.TryEnter();
        time.Advance(TimeSpan.FromSeconds(1));
        var afterAMinute = gate.TryEnter();
        var again = gate.TryEnter();

        Assert.True(first);
        Assert.False(tooSoon);
        Assert.True(afterAMinute);
        Assert.False(again);
    }

    private sealed class ManualTime : TimeProvider
    {
        private long _ticks = 1_000_000;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }
}
