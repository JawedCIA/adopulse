namespace AdoPulse.AzureDevOps.Tests.Support;

/// <summary>A clock that only moves when a test moves it.</summary>
public sealed class TestClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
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
