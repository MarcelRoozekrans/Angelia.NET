namespace Angelia.NET.Security;

/// <summary>Lets one caller through per interval, whatever became of the one before.</summary>
internal sealed class RefreshGate(TimeProvider time, TimeSpan interval)
{
    private long _last = long.MinValue;

    /// <summary>True for the first call, and then for the first call once <paramref name="interval"/> has passed.</summary>
    public bool TryEnter()
    {
        var now = time.GetTimestamp();
        var last = Interlocked.Read(ref _last);
        if (last != long.MinValue && time.GetElapsedTime(last, now) < interval)
        {
            return false;
        }

        return Interlocked.CompareExchange(ref _last, now, last) == last;
    }
}
