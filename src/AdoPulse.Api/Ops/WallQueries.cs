using AdoPulse.Api.Environments;
using AdoPulse.Collector;
using AdoPulse.Collector.Jobs;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Ops;

/// <summary>
/// The wall's figures for today and the last hour (F-086): people active, counted once each and never named, and
/// production deployments finished, by the Overview's rule. "Today" starts at the viewer's local midnight.
/// </summary>
public sealed record WallTodayResponse(
    Guid ConnectionId,
    DateTimeOffset Since,
    IReadOnlyList<CollectionFreshness> Freshness,
    int? ActiveUsersLastHour,
    int? ActiveUsersToday,
    int? ProductionDeploymentsToday,
    DateTimeOffset? DeploymentsAsOf);

public sealed class WallQueries(AdoPulseDbContext db, CollectorStatusQuery collector, TimeProvider time)
{
    /// <summary>The furthest back "today" may start: a viewer's midnight is never more than 24 hours ago.</summary>
    public static readonly TimeSpan LongestDay = TimeSpan.FromHours(24);

    public async Task<WallTodayResponse> TodayAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, DateTimeOffset since, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var now = time.GetUtcNow();
        // Activity is stored per UTC hour: the hour that holds the viewer's midnight counts for today.
        var firstHour = new DateTimeOffset(since.UtcDateTime.Year, since.UtcDateTime.Month, since.UtcDateTime.Day, since.UtcDateTime.Hour, 0, 0, TimeSpan.Zero);
        var thisHour = new DateTimeOffset(now.UtcDateTime.Year, now.UtcDateTime.Month, now.UtcDateTime.Day, now.UtcDateTime.Hour, 0, 0, TimeSpan.Zero);
        var previousHour = thisHour.AddHours(-1);

        var activity = await db.UserActivities.AsNoTracking()
            .Where(row => row.ProfileId == profile.Id && collections.Contains(row.Collection) && row.Hour >= firstHour)
            .Select(row => new { row.Hour, row.PersonId })
            .ToListAsync(cancellationToken);
        var scans = await db.UsageScans.AsNoTracking()
            .Where(scan => scan.ProfileId == profile.Id && collections.Contains(scan.Collection))
            .Select(scan => new { scan.Collection, scan.ReadAt })
            .ToListAsync(cancellationToken);
        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && status.Job == UsageJob.JobName)
            .ToList();
        var freshness = collections.Select(collection => new CollectionFreshness(collection,
            scans.Where(scan => scan.Collection == collection).Max(scan => scan.ReadAt),
            statuses.FirstOrDefault(status => status.Collection == collection)?.State ?? "never")).ToList();
        var usageRead = scans.Any(scan => scan.ReadAt is not null);
        int People(IEnumerable<string> people) => people.Distinct(StringComparer.Ordinal).Count();

        var (deployments, asOf) = await ProductionAsync(profile, collections, since, cancellationToken);
        return new WallTodayResponse(profile.Id, since, freshness,
            usageRead ? People(activity.Where(row => row.Hour >= previousHour).Select(row => row.PersonId)) : null,
            usageRead ? People(activity.Select(row => row.PersonId)) : null,
            deployments, asOf);
    }

    /// <summary>Production deployments finished since <paramref name="since"/>, canceled and skipped not counted (the Overview's rule).</summary>
    private async Task<(int?, DateTimeOffset?)> ProductionAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var tiers = await EnvironmentTiers.Resolver.LoadAsync(db, profile.Id, cancellationToken);
        var names = await db.EnvironmentDeployments.AsNoTracking()
            .Where(deployment => deployment.ProfileId == profile.Id && collections.Contains(deployment.Collection) && deployment.FinishTime >= since
                && deployment.Result != "canceled" && deployment.Result != "skipped")
            .Select(deployment => deployment.Environment)
            .ToListAsync(cancellationToken);
        var yamlRead = await db.EnvironmentScans.AsNoTracking()
            .Where(scan => scan.ProfileId == profile.Id && collections.Contains(scan.Collection))
            .MaxAsync(scan => scan.ReadAt, cancellationToken);
        var releaseRead = await db.ReleaseScans.AsNoTracking()
            .Where(scan => scan.ProfileId == profile.Id && collections.Contains(scan.Collection))
            .MaxAsync(scan => scan.ReadAt, cancellationToken);
        var asOf = yamlRead is null ? releaseRead : releaseRead is null || yamlRead > releaseRead ? yamlRead : releaseRead;
        return asOf is null ? (null, null) : (names.Count(name => tiers.TierOf(name) == EnvironmentTiers.Production), asOf);
    }
}
