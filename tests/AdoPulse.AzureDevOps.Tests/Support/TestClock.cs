namespace AdoPulse.AzureDevOps.Tests.Support;

/// <summary>A clock that only moves when a test moves it; timestamps (for durations) move with it.</summary>
public sealed class TestClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;
    private long _ticks;

    public override DateTimeOffset GetUtcNow() => _now;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Read(ref _ticks);

    public void Advance(TimeSpan by)
    {
        _now += by;
        Interlocked.Add(ref _ticks, by.Ticks);
    }
}

/// <summary>Records the waits the retry handler asks for and returns at once.</summary>
public sealed class RecordedDelays
{
    public List<TimeSpan> Waits { get; } = [];

    public Task Delay(TimeSpan wait, CancellationToken cancellationToken)
    {
        lock (Waits)
        {
            Waits.Add(wait);
        }
        return Task.CompletedTask;
    }
}
