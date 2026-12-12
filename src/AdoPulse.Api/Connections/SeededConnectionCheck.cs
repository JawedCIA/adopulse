namespace AdoPulse.Api.Connections;

/// <summary>The connections <see cref="ConnectionSeeder"/> created in this run, waiting for their first check (F-075).</summary>
public sealed class SeededConnections
{
    private readonly List<Guid> _created = [];
    private int _attempts;
    private volatile bool _finished;

    public IReadOnlyList<Guid> Created
    {
        get
        {
            lock (_created)
            {
                return [.. _created];
            }
        }
    }

    /// <summary>How many checks were run, over all seeded connections.</summary>
    public int AttemptsMade => Volatile.Read(ref _attempts);

    /// <summary>True once every seeded connection has had its checks.</summary>
    public bool Finished => _finished;

    internal void Add(Guid id)
    {
        lock (_created)
        {
            _created.Add(id);
        }
    }

    internal void Attempted() => Interlocked.Increment(ref _attempts);

    internal void Finish() => _finished = true;
}

/// <summary>
/// F-075: runs the capability check (as Test connection does) once for each connection created from
/// Connections:Seed in this run, in the background after startup, so pages that need it fill in without a click. A
/// check that learns nothing (the server not answering yet, as when the Docker demo's simulated server is still
/// starting) is tried again, up to <see cref="Attempts"/> times. Connections that already existed are never checked
/// here. The check calls only that connection's own server.
/// </summary>
public sealed partial class SeededConnectionCheck(
    IServiceScopeFactory scopes, SeededConnections seeded, SeededConnectionCheck.Settings settings, TimeProvider time,
    ILogger<SeededConnectionCheck> logger) : BackgroundService
{
    public const int Attempts = 3;

    /// <summary>The wait between attempts; tests shorten it.</summary>
    public sealed class Settings
    {
        public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(15);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Never hold up startup: the seeder has run by now (it starts first), and the check goes on in the background.
        await Task.Yield();
        try
        {
            foreach (var id in seeded.Created)
            {
                await CheckAsync(id, stoppingToken);
            }
        }
        finally
        {
            seeded.Finish();
        }
    }

    private async Task CheckAsync(Guid id, CancellationToken stoppingToken)
    {
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            ConnectionTestResponse? result;
            await using (var scope = scopes.CreateAsyncScope())
            {
                result = await scope.ServiceProvider.GetRequiredService<ConnectionTester>().TestAsync(id, stoppingToken);
            }
            seeded.Attempted();
            if (result is null)
            {
                return;
            }
            if (result.Succeeded || result.Areas.Count > 0)
            {
                LogChecked(id, result.Summary);
                return;
            }
            LogNotYet(id, attempt, result.Summary);
            if (attempt < Attempts)
            {
                await Task.Delay(settings.RetryDelay, time, stoppingToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Checked the seeded connection {ConnectionId}: {Summary}")]
    private partial void LogChecked(Guid connectionId, string summary);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The seeded connection {ConnectionId} could not be checked yet (attempt {Attempt}): {Summary}")]
    private partial void LogNotYet(Guid connectionId, int attempt, string summary);
}
