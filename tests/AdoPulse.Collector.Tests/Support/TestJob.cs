namespace AdoPulse.Collector.Tests.Support;

/// <summary>A job whose interval and behavior a test chooses; counts and records its runs.</summary>
public sealed class TestJob(string name = "test", int intervalSeconds = 30, bool enabled = true) : ICollectorJob
{
    private int _runs;

    public string Name => name;

    public JobSettings Settings { get; } = new() { Enabled = enabled, IntervalSeconds = intervalSeconds };

    /// <summary>What a run does; by default it reports 5 items at once.</summary>
    public Func<CollectorJobContext, CancellationToken, Task<int>> Behavior { get; set; } = (_, _) => Task.FromResult(5);

    public Func<Data.ConnectionProfile, string?> Skip { get; set; } = _ => null;

    public int Runs => _runs;

    public List<(string Profile, string Collection)> Seen { get; } = [];

    public string? SkipReason(Data.ConnectionProfile profile) => Skip(profile);

    public Task<int> RunAsync(CollectorJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        Interlocked.Increment(ref _runs);
        lock (Seen)
        {
            Seen.Add((context.Profile.Name, context.Collection));
        }
        return Behavior(context, cancellationToken);
    }
}
