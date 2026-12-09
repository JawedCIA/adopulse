using AdoPulse.AzureDevOps;
using AdoPulse.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AdoPulse.Collector.Tests.Support;

/// <summary>
/// The collector wired as the app wires it, on a migrated SQLite file, with a clock the test moves
/// and an Azure DevOps stand-in per profile name. The background loop is not started: tests call
/// the scheduler directly.
/// </summary>
public sealed class CollectorHarness : IAsyncDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("adopulse-collector-").FullName;
    private readonly ServiceProvider _services;

    private CollectorHarness(IReadOnlyDictionary<string, string?> settings, Action<IServiceCollection>? configure)
    {
        var connectionString = $"Data Source={Path.Combine(_folder, "adopulse.db")}";
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(settings))
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddScoped(_ => AdoPulseDbContextFactory.Create(new DatabaseOptions { Provider = "Sqlite", ConnectionString = connectionString }));
        services.AddSingleton<IAdoClientFactory>(Clients);
        services.AddAdoPulseCollector(configuration, runInBackground: false);
        configure?.Invoke(services);
        _services = services.BuildServiceProvider();
    }

    public TestClock Clock { get; } = new(new DateTimeOffset(2026, 11, 16, 9, 0, 0, TimeSpan.Zero));

    public FakeClientFactory Clients { get; } = new();

    public IServiceProvider Services => _services;

    public CollectorScheduler Scheduler => _services.GetRequiredService<CollectorScheduler>();

    public static async Task<CollectorHarness> StartAsync(
        IReadOnlyDictionary<string, string?>? settings = null, Action<IServiceCollection>? configure = null)
    {
        var harness = new CollectorHarness(settings ?? new Dictionary<string, string?>(), configure);
        await using var scope = harness._services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().Database.MigrateAsync(TestContext.Current.CancellationToken);
        return harness;
    }

    /// <summary>Replaces the registered jobs with <paramref name="jobs"/>.</summary>
    public static Action<IServiceCollection> OnlyJobs(params ICollectorJob[] jobs) => services =>
    {
        services.RemoveAll<ICollectorJob>();
        foreach (var job in jobs)
        {
            services.AddSingleton(job);
        }
    };

    /// <summary>Keeps only the real agents job, for tests that count its runs.</summary>
    public static Action<IServiceCollection> AgentsJobOnly => services =>
    {
        foreach (var other in services.Where(d => d.ServiceType == typeof(ICollectorJob) && d.ImplementationType != typeof(Jobs.AgentsJob)).ToList())
        {
            services.Remove(other);
        }
    };

    public async Task<ConnectionProfile> AddProfileAsync(string name, string[]? collections = null, params ProbeArea[] probeAreas)
    {
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        var profile = new ConnectionProfile
        {
            Id = Guid.NewGuid(),
            Name = name,
            Kind = "Server",
            BaseUrl = $"https://{name.ToLowerInvariant()}.example.local/tfs",
            Collections = [.. collections ?? ["DefaultCollection"]],
            ApiVersion = "7.0",
            AuthMode = "Pat",
            ProtectedSecret = "protected",
            ProbeAreas = [.. probeAreas],
            Version = Guid.NewGuid(),
            CreatedAt = Clock.GetUtcNow(),
            UpdatedAt = Clock.GetUtcNow(),
        };
        db.ConnectionProfiles.Add(profile);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return profile;
    }

    /// <summary>Replaces a profile's probe results, as a new Test connection would.</summary>
    public async Task SetProbeAreasAsync(Guid profileId, params ProbeArea[] probeAreas)
    {
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        var profile = await db.ConnectionProfiles.SingleAsync(candidate => candidate.Id == profileId, TestContext.Current.CancellationToken);
        profile.ProbeAreas = [.. probeAreas];
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public async Task<List<CollectorRun>> RunsAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().CollectorRuns.AsNoTracking()
            .OrderBy(run => run.Id).ToListAsync(TestContext.Current.CancellationToken);
    }

    public async Task<List<AgentSnapshot>> SnapshotsAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().AgentSnapshots.AsNoTracking()
            .OrderBy(snapshot => snapshot.Id).ToListAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Starts every due run and waits until all have finished.</summary>
    public async Task TickAsync()
    {
        await Scheduler.RunDueAsync(TestContext.Current.CancellationToken);
        await Scheduler.WhenIdleAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }
}

/// <summary>Hands out clients whose transport is chosen per profile name; records each request made.</summary>
public sealed class FakeClientFactory : IAdoClientFactory
{
    private readonly Dictionary<string, Func<AdoConnection, AdoClient>> _byProfile = new(StringComparer.Ordinal);

    public int Created { get; private set; }

    public void Serve(string profileName, Func<AdoConnection, AdoClient> create) => _byProfile[profileName] = create;

    public void Serve(string profileName, Func<HttpMessageHandler> transport) =>
        Serve(profileName, connection => AdoClient.Create(connection, transport: transport(),
            hooks: new AdoClientHooks { Delay = (_, _) => Task.CompletedTask }));

    public AdoClient Create(ConnectionProfile profile)
    {
        Created++;
        var connection = new AdoConnection { BaseUrl = new Uri(profile.BaseUrl), AuthMode = AdoAuthMode.Pat, Secret = "example-pat" };
        // Profiles without their own stand-in get a server that answers every call with an empty 200.
        return _byProfile.TryGetValue(profile.Name, out var create)
            ? create(connection)
            : AdoClient.Create(connection, transport: FakeAdo.Always(System.Net.HttpStatusCode.OK));
    }
}

/// <summary>
/// A clock the test moves (F-099): the date (<see cref="Advance"/>) and elapsed time (<see cref="Elapse"/>) change only
/// when the test says so, never with real time, so a busy machine cannot run a job out of its time budget. Timers made
/// through the clock, such as the scheduler's run limit, fire when <see cref="Elapse"/> reaches them.
/// </summary>
public sealed class TestClock(DateTimeOffset start) : TimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<TestTimer> _timers = [];
    private DateTimeOffset _now = start;
    private long _elapsed;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _now;
        }
    }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <summary>Elapsed time as <see cref="Elapse"/> moved it, in ticks; real time never adds to it.</summary>
    public override long GetTimestamp()
    {
        lock (_gate)
        {
            return _elapsed;
        }
    }

    /// <summary>Moves the date forward, as between two collector ticks; elapsed time and timers stay put.</summary>
    public void Advance(TimeSpan by)
    {
        lock (_gate)
        {
            _now += by;
        }
    }

    /// <summary>
    /// Makes elapsed time jump forward without waiting, so a test can play a slow server deterministically: the jobs'
    /// time budgets see the time pass, and the timers it reaches fire.
    /// </summary>
    public void Elapse(TimeSpan by)
    {
        List<TestTimer> due;
        lock (_gate)
        {
            _elapsed += by.Ticks;
            due = [.. _timers.Where(timer => timer.DueAt <= _elapsed)];
            foreach (var timer in due)
            {
                if (timer.Period is { } period)
                {
                    timer.DueAt = _elapsed + period.Ticks;
                }
                else
                {
                    _timers.Remove(timer);
                }
            }
        }

        foreach (var timer in due)
        {
            timer.Fire();
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new TestTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    private void Schedule(TestTimer timer, TimeSpan dueTime, TimeSpan period)
    {
        lock (_gate)
        {
            _timers.Remove(timer);
            if (dueTime == Timeout.InfiniteTimeSpan)
            {
                return;
            }

            timer.DueAt = _elapsed + dueTime.Ticks;
            timer.Period = period == Timeout.InfiniteTimeSpan || period == TimeSpan.Zero ? null : period;
            _timers.Add(timer);
        }
    }

    private void Remove(TestTimer timer)
    {
        lock (_gate)
        {
            _timers.Remove(timer);
        }
    }

    private sealed class TestTimer(TestClock clock, TimerCallback callback, object? state) : ITimer
    {
        public long DueAt { get; set; }

        public TimeSpan? Period { get; set; }

        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            clock.Schedule(this, dueTime, period);
            return true;
        }

        public void Dispose() => clock.Remove(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
