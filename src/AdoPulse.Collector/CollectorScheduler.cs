using System.Collections.Concurrent;
using AdoPulse.AzureDevOps;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector;

/// <summary>
/// Decides what is due and runs it. Each (profile, collection, job) has its own schedule, and a server-wide job one
/// per profile (F-081, recorded under <see cref="CollectorRun.AllCollections"/>); a run still
/// going when the next is due makes that next one skip (logged and counted), so a job never overlaps
/// with itself. Runs go on in parallel up to Collector:MaxConcurrentRuns, each in its own scope, so a
/// slow or failing profile never holds back another.
/// </summary>
public sealed partial class CollectorScheduler(
    IServiceScopeFactory scopes,
    IEnumerable<ICollectorJob> jobs,
    IAdoClientFactory clients,
    IOptions<CollectorOptions> options,
    TimeProvider time,
    ILogger<CollectorScheduler> logger) : IDisposable, IAsyncDisposable
{
    private readonly ConcurrentDictionary<RunKey, Slot> _slots = new();
    private readonly ConcurrentDictionary<RunKey, Task> _runs = new();
    private readonly CancellationTokenSource _stopping = new();
    private SemaphoreSlim? _gate;
    private int _disposed;

    /// <summary>Starts every run that is due now and returns without waiting for them.</summary>
    public async Task RunDueAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        _gate ??= new SemaphoreSlim(settings.MaxConcurrentRuns);
        var enabled = jobs.Where(job => job.Settings.Enabled).ToList();
        if (enabled.Count == 0 || Volatile.Read(ref _disposed) == 1 || _stopping.IsCancellationRequested)
        {
            return;
        }

        List<ConnectionProfile> profiles;
        await using (var scope = scopes.CreateAsyncScope())
        {
            profiles = await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().ConnectionProfiles
                .AsNoTracking().ToListAsync(cancellationToken);
        }

        var now = time.GetUtcNow();
        foreach (var profile in profiles)
        {
            foreach (var (collection, job) in RunsOf(profile, enabled))
            {
                var key = new RunKey(profile.Id, collection, job.Name);
                var slot = _slots.GetOrAdd(key, _ => new Slot(now));
                if (now < slot.NextDueAt)
                {
                    continue;
                }
                slot.NextDueAt = now + job.Settings.Interval;
                if (_runs.TryGetValue(key, out var previous) && !previous.IsCompleted)
                {
                    Interlocked.Increment(ref slot.OverlapSkips);
                    LogOverlapSkipped(job.Name, profile.Name, collection);
                    continue;
                }
                _runs[key] = RunAsync(profile, collection, job);
            }
        }
    }

    /// <summary>Each job's runs for a profile: one per collection, or one for all of them for a server-wide job.</summary>
    public static IEnumerable<(string Collection, ICollectorJob Job)> RunsOf(ConnectionProfile profile, IReadOnlyList<ICollectorJob> jobs)
    {
        foreach (var job in jobs.Where(job => job.ServerWide))
        {
            yield return (CollectorRun.AllCollections, job);
        }
        foreach (var collection in profile.Collections)
        {
            foreach (var job in jobs.Where(job => !job.ServerWide))
            {
                yield return (collection, job);
            }
        }
    }

    /// <summary>Waits until every run started so far has finished.</summary>
    public Task WhenIdleAsync() => Task.WhenAll(_runs.Values);

    /// <summary>How many times this job was due for this profile and collection while its previous run was still going.</summary>
    public int OverlapSkips(Guid profileId, string collection, string job) =>
        _slots.TryGetValue(new RunKey(profileId, collection, job), out var slot) ? Volatile.Read(ref slot.OverlapSkips) : 0;

    /// <summary>Cancels runs in flight (they are recorded as stopped) and waits for them. Safe to call more than once, and after disposal.</summary>
    public async Task StopAsync()
    {
        if (Volatile.Read(ref _disposed) == 0)
        {
            await _stopping.CancelAsync();
        }
        await WhenIdleAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }
        await _stopping.CancelAsync();
        await WhenIdleAsync();
        _stopping.Dispose();
        _gate?.Dispose();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }
        _stopping.Cancel();
        // Runs end promptly once cancelled; wait briefly so none touches the gate after it is gone.
        Task.WhenAll(_runs.Values).Wait(TimeSpan.FromSeconds(10));
        _stopping.Dispose();
        _gate?.Dispose();
    }

    private async Task RunAsync(ConnectionProfile profile, string collection, ICollectorJob job)
    {
        await Task.Yield();
        await _gate!.WaitAsync(CancellationToken.None);
        try
        {
            await using var recordScope = scopes.CreateAsyncScope();
            var records = recordScope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
            var run = new CollectorRun
            {
                ProfileId = profile.Id,
                Collection = collection,
                Job = job.Name,
                StartedAt = time.GetUtcNow(),
            };
            records.CollectorRuns.Add(run);
            await records.SaveChangesAsync(CancellationToken.None);

            (run.Outcome, run.ItemCount, run.Error) = await ExecuteAsync(profile, collection, job, run.StartedAt);
            run.FinishedAt = time.GetUtcNow();
            await records.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Recording itself failed (for example the database is unavailable); the next run tries again.
            LogRecordFailed(job.Name, profile.Name, collection, error.GetType().Name);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<(string Outcome, int Items, string? Error)> ExecuteAsync(
        ConnectionProfile profile, string collection, ICollectorJob job, DateTimeOffset startedAt)
    {
        if (job.SkipReason(profile) is { } reason)
        {
            return (CollectorRun.Skipped, 0, reason);
        }

        var limit = TimeSpan.FromSeconds(options.Value.RunTimeoutSeconds);
        // The run limit counts on the same clock as the jobs' own time budgets (F-099).
        using var overtime = new CancellationTokenSource(limit, time);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token, overtime.Token);
        try
        {
            // The job writes through its own context, so a failed run never saves half its data.
            await using var jobScope = scopes.CreateAsyncScope();
            using var client = clients.Create(profile);
            var context = new CollectorJobContext(profile, collection, client, jobScope.ServiceProvider.GetRequiredService<AdoPulseDbContext>(), startedAt);
            var items = await job.RunAsync(context, timeout.Token);
            return (CollectorRun.Succeeded, items, null);
        }
        catch (AdoException error)
        {
            return (CollectorRun.Failed, 0, error.Message);
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            return (CollectorRun.Stopped, 0, "The collector stopped during this run.");
        }
        catch (OperationCanceledException) when (overtime.IsCancellationRequested)
        {
            return (CollectorRun.Failed, 0, $"The run took longer than {limit.TotalSeconds:0} seconds and was stopped.");
        }
        catch (Exception error)
        {
            // The type only: an unexpected exception's message could carry anything.
            LogUnexpected(job.Name, profile.Name, collection, error.GetType().Name);
            return (CollectorRun.Failed, 0, $"Unexpected error ({error.GetType().Name}).");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped the {Job} run for {Profile}/{Collection}: the previous run is still going.")]
    private partial void LogOverlapSkipped(string job, string profile, string collection);

    [LoggerMessage(Level = LogLevel.Error, Message = "The {Job} run for {Profile}/{Collection} failed unexpectedly ({ErrorType}).")]
    private partial void LogUnexpected(string job, string profile, string collection, string errorType);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not record the {Job} run for {Profile}/{Collection} ({ErrorType}).")]
    private partial void LogRecordFailed(string job, string profile, string collection, string errorType);

    private readonly record struct RunKey(Guid ProfileId, string Collection, string Job);

    private sealed class Slot(DateTimeOffset nextDueAt)
    {
        public DateTimeOffset NextDueAt { get; set; } = nextDueAt;

        public int OverlapSkips;
    }
}
