using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Collector;

/// <summary>
/// One job's freshness for one profile and collection, or for all of a profile's collections (Collection null) for a
/// server-wide job such as agents and queue (F-081). State: <c>never</c> (not collected yet),
/// <c>ok</c>, <c>late</c> (no success within three intervals), <c>failing</c> (the last finished run
/// failed), or <c>skipped</c> (the job does not apply; <see cref="LastError"/> says why).
/// </summary>
public sealed record CollectorJobStatus(
    Guid ProfileId,
    string ProfileName,
    string? Collection,
    string Job,
    int IntervalSeconds,
    DateTimeOffset? LastStartedAt,
    DateTimeOffset? LastFinishedAt,
    DateTimeOffset? LastSuccessAt,
    string? LastOutcome,
    string? LastError,
    int? ItemCount,
    int? LagSeconds,
    string State,
    int OverlapSkips);

/// <summary>Builds <see cref="CollectorJobStatus"/> for every profile, collection, and enabled job.</summary>
public sealed class CollectorStatusQuery(
    AdoPulseDbContext db, IEnumerable<ICollectorJob> jobs, CollectorScheduler scheduler, TimeProvider time)
{
    public const int LateAfterIntervals = 3;

    public async Task<IReadOnlyList<CollectorJobStatus>> GetAsync(CancellationToken cancellationToken)
    {
        var enabled = jobs.Where(job => job.Settings.Enabled).ToList();
        var profiles = await db.ConnectionProfiles.AsNoTracking().OrderBy(profile => profile.Name).ToListAsync(cancellationToken);
        var now = time.GetUtcNow();
        var statuses = new List<CollectorJobStatus>();

        foreach (var profile in profiles)
        {
            foreach (var (collection, job) in CollectorScheduler.RunsOf(profile, enabled))
            {
                var runs = db.CollectorRuns.AsNoTracking()
                    .Where(run => run.ProfileId == profile.Id && run.Collection == collection && run.Job == job.Name);
                var latest = await runs.OrderByDescending(run => run.StartedAt).FirstOrDefaultAsync(cancellationToken);
                var finished = await runs.Where(run => run.Outcome != null)
                    .OrderByDescending(run => run.StartedAt).FirstOrDefaultAsync(cancellationToken);
                var success = await runs.Where(run => run.Outcome == CollectorRun.Succeeded)
                    .OrderByDescending(run => run.StartedAt).FirstOrDefaultAsync(cancellationToken);

                int? lag = success?.FinishedAt is { } at ? (int)Math.Max(0, (now - at).TotalSeconds) : null;
                statuses.Add(new CollectorJobStatus(
                    profile.Id, profile.Name, job.ServerWide ? null : collection, job.Name, job.Settings.IntervalSeconds,
                    latest?.StartedAt, finished?.FinishedAt, success?.FinishedAt,
                    finished?.Outcome, finished?.Outcome == CollectorRun.Succeeded ? null : finished?.Error,
                    success?.ItemCount, lag,
                    State(finished, lag, job.Settings),
                    scheduler.OverlapSkips(profile.Id, collection, job.Name)));
            }
        }
        return statuses;
    }

    private static string State(CollectorRun? finished, int? lagSeconds, JobSettings settings) => finished?.Outcome switch
    {
        null => "never",
        CollectorRun.Skipped => "skipped",
        CollectorRun.Failed => "failing",
        _ when lagSeconds is null || lagSeconds > settings.IntervalSeconds * LateAfterIntervals => "late",
        _ => "ok",
    };
}
