namespace Circus.Time;

public sealed class MonotonicClock : IClock
{
    private readonly IClock _inner;
    private long _latestTicks;

    public MonotonicClock(IClock? inner = null)
    {
        _inner = inner ?? new SystemClock();
        _latestTicks = _inner.GetCurrentTime().Ticks;
    }

    public DateTime GetCurrentTime()
    {
        var now = _inner.GetCurrentTime();

        while (true)
        {
            var latest = Interlocked.Read(ref _latestTicks);
            if (now.Ticks <= latest)
                return new DateTime(latest, now.Kind);

            if (Interlocked.CompareExchange(ref _latestTicks, now.Ticks, latest) == latest)
                return now;
        }
    }
}
