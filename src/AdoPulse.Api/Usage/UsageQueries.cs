using System.Globalization;
using AdoPulse.Api.Ops;
using AdoPulse.Collector;
using AdoPulse.Collector.Jobs;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Usage;

/// <summary>Who was active (F-050): counts for everyone, and names for Admins.</summary>
public sealed class UsageQueries(AdoPulseDbContext db, CollectorStatusQuery collector, TimeProvider time)
{
    public const string DefaultWindow = "7d";

    public const int PeopleListed = 500;

    public static readonly IReadOnlyDictionary<string, int> Windows = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["7d"] = 7,
        ["30d"] = 30,
    };

    public async Task<UsageResponse> UsageAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, string window, string? project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var now = time.GetUtcNow();
        var days = Windows[window];
        var rows = await RowsAsync(profile, collections, project, now.AddDays(-Math.Max(days, 30)), cancellationToken);
        var since = now.AddDays(-days);
        var inWindow = rows.Where(row => row.Hour >= since).ToList();

        int People(IEnumerable<UserActivity> activity) => activity.Select(row => row.PersonId).Distinct(StringComparer.Ordinal).Count();
        var firstDay = now.UtcDateTime.Date.AddDays(-(days - 1));
        var perDay = inWindow.ToLookup(row => row.Hour.UtcDateTime.Date);
        var daily = Enumerable.Range(0, days).Select(offset => firstDay.AddDays(offset))
            .Select(day => new UsageDay(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), People(perDay[day])))
            .ToList();
        var kinds = UserActivity.Kinds
            .Select(kind => inWindow.Where(row => row.Kind == kind).ToList())
            .Select((activity, index) => new UsageKind(UserActivity.Kinds[index], People(activity), activity.Sum(row => row.Count)))
            .ToList();
        var busiest = inWindow.GroupBy(row => row.Hour)
            .Select(hour => new UsageHour(hour.Key, People(hour), hour.Sum(row => row.Count)))
            .OrderByDescending(hour => hour.People).ThenByDescending(hour => hour.Actions).ThenByDescending(hour => hour.Start)
            .FirstOrDefault();

        var scans = await db.UsageScans.AsNoTracking()
            .Where(scan => scan.ProfileId == profile.Id && collections.Contains(scan.Collection))
            .ToListAsync(cancellationToken);
        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && status.Job == UsageJob.JobName)
            .ToList();
        var freshness = collections.Select(collection => new CollectionFreshness(collection,
            scans.Where(scan => scan.Collection == collection).Max(scan => scan.ReadAt),
            statuses.FirstOrDefault(status => status.Collection == collection)?.State ?? "never")).ToList();
        var projects = scans.Select(scan => scan.Project)
            .Concat(await db.UserActivities.AsNoTracking()
                .Where(row => row.ProfileId == profile.Id && collections.Contains(row.Collection))
                .Select(row => row.Project).Distinct().ToListAsync(cancellationToken))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

        return new UsageResponse(profile.Id, freshness, window,
            People(rows.Where(row => row.Hour >= now.AddHours(-24))), People(rows.Where(row => row.Hour >= now.AddDays(-7))),
            People(rows.Where(row => row.Hour >= now.AddDays(-30))), daily, kinds, busiest, projects);
    }

    public async Task<UsagePeopleResponse> PeopleAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, string window, string? project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var rows = await RowsAsync(profile, collections, project, time.GetUtcNow().AddDays(-Windows[window]), cancellationToken);
        int Of(IEnumerable<UserActivity> activity, string kind) => activity.Where(row => row.Kind == kind).Sum(row => row.Count);
        var people = rows.GroupBy(row => row.PersonId, StringComparer.Ordinal)
            .Select(person =>
            {
                var latest = person.MaxBy(row => row.Hour)!;
                return new UsagePerson(latest.DisplayName, latest.Account, person.Sum(row => row.Count),
                    new UsageActions(Of(person, UserActivity.WorkItem), Of(person, UserActivity.Build), Of(person, UserActivity.PullRequest), Of(person, UserActivity.Push)),
                    latest.Hour);
            })
            .OrderByDescending(person => person.Actions).ThenByDescending(person => person.LastActive).ThenBy(person => person.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new UsagePeopleResponse(profile.Id, window, [.. people.Take(PeopleListed)], people.Count > PeopleListed, ActivityLogUrl(profile.BaseUrl));
    }

    /// <summary>The server's own activity log page (Server administration FAQ: <c>http://MyServer:8080/tfs/_oi/</c>), from the profile's base URL.</summary>
    public static string ActivityLogUrl(string baseUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        return $"{baseUrl.TrimEnd('/')}/_oi/";
    }

    private async Task<List<UserActivity>> RowsAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, string? project, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var rows = await db.UserActivities.AsNoTracking()
            .Where(row => row.ProfileId == profile.Id && collections.Contains(row.Collection) && row.Hour >= since)
            .ToListAsync(cancellationToken);
        // Project names compare without regard to case, as Azure DevOps does.
        return string.IsNullOrEmpty(project) ? rows : [.. rows.Where(row => string.Equals(row.Project, project, StringComparison.OrdinalIgnoreCase))];
    }
}
