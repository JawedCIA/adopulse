using System.Globalization;
using AdoPulse.Api.Ops;
using AdoPulse.Collector;
using AdoPulse.Collector.Jobs;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Insights;

/// <summary>Reads pull request health (F-043) for the Pull requests page.</summary>
public sealed class PullRequestQueries(AdoPulseDbContext db, CollectorStatusQuery collector, TimeProvider time)
{
    public const string DefaultWindow = "7d";

    /// <summary>How many of the oldest open pull requests are listed.</summary>
    public const int OldestListed = 20;

    public static readonly IReadOnlyDictionary<string, int> Windows = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["7d"] = 7,
        ["30d"] = 30,
    };

    private static readonly (string Name, double UpToDays)[] _buckets =
        [("under1d", 1), ("1to3d", 3), ("3to7d", 7), ("7to30d", 30), ("over30d", double.MaxValue)];

    public async Task<PullRequestsResponse> PullRequestsAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, string window, string? project, string? repository,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var now = time.GetUtcNow();
        var since = now.AddDays(-Windows[window]);
        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && status.Job == PullRequestsJob.JobName)
            .ToList();

        var freshness = new List<CollectionFreshness>();
        var projects = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var choices = new SortedSet<(string Project, string Repository)>();
        var open = new List<PullRequestRecord>();
        var closed = new List<PullRequestRecord>();
        foreach (var collection in collections)
        {
            var scans = await db.PullRequestScans.AsNoTracking()
                .Where(scan => scan.ProfileId == profile.Id && scan.Collection == collection)
                .ToListAsync(cancellationToken);
            var status = statuses.FirstOrDefault(candidate => candidate.Collection == collection);
            freshness.Add(new CollectionFreshness(collection, scans.Max(scan => scan.ReadAt), status?.State ?? "never"));
            projects.UnionWith(scans.Select(scan => scan.Project));

            var rows = await db.PullRequestRecords.AsNoTracking()
                .Where(pr => pr.ProfileId == profile.Id && pr.Collection == collection && (pr.Status == "active" || pr.ClosedDate >= since))
                .ToListAsync(cancellationToken);
            foreach (var row in rows)
            {
                projects.Add(row.Project);
                choices.Add((row.Project, row.Repository));
            }
            // Names compare without regard to case, as Azure DevOps does.
            var chosen = rows.Where(pr =>
                (string.IsNullOrEmpty(project) || string.Equals(pr.Project, project, StringComparison.OrdinalIgnoreCase))
                && (string.IsNullOrEmpty(repository) || string.Equals(pr.Repository, repository, StringComparison.OrdinalIgnoreCase)));
            foreach (var pr in chosen)
            {
                (pr.Status == "active" ? open : closed).Add(pr);
            }
        }

        var ready = open.Where(pr => !pr.IsDraft).ToList();
        double Age(PullRequestRecord pr) => Math.Max(0, (now - pr.CreatedDate).TotalDays);
        var openSummary = new OpenPullRequests(
            ready.Count,
            open.Count - ready.Count,
            ready.Count(pr => pr.MergeStatus == "conflicts"),
            ready.Count(pr => pr.Approvals == 0 && pr.Rejections == 0 && pr.WaitingForAuthor == 0),
            ready.Count(pr => pr.Rejections > 0 || pr.WaitingForAuthor > 0),
            [.. _buckets.Select((bucket, index) => new AgeBucket(bucket.Name, ready.Count(pr =>
                Age(pr) < bucket.UpToDays && (index == 0 || Age(pr) >= _buckets[index - 1].UpToDays))))]);

        var completed = closed.Where(pr => pr.Status == "completed").ToList();
        var closedSummary = new ClosedPullRequests(
            completed.Count, closed.Count(pr => pr.Status == "abandoned"), Median(HoursToComplete(completed)), Percentile(HoursToComplete(completed), 0.9));

        var repositories = open.Concat(closed)
            .GroupBy(pr => (pr.Collection, pr.Project, pr.Repository))
            .Select(group =>
            {
                var groupOpen = group.Where(pr => pr.Status == "active" && !pr.IsDraft).ToList();
                var groupCompleted = group.Where(pr => pr.Status == "completed").ToList();
                return new RepositoryPullRequests(group.Key.Collection, group.Key.Project, group.Key.Repository, groupOpen.Count,
                    groupOpen.Count == 0 ? null : groupOpen.Max(Age), groupCompleted.Count, Median(HoursToComplete(groupCompleted)));
            })
            .OrderBy(item => item.Project, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Repository, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var oldest = ready
            .OrderBy(pr => pr.CreatedDate).ThenBy(pr => pr.PullRequestId)
            .Take(OldestListed)
            .Select(pr => new OpenPullRequest(pr.Collection, pr.Project, pr.Repository, pr.PullRequestId, pr.Title, pr.CreatedDate, Age(pr),
                pr.MergeStatus == "conflicts", pr.Approvals, pr.Rejections, pr.WaitingForAuthor, pr.RequiredWithoutVote,
                PullRequestUrl(profile.BaseUrl, pr.Collection, pr.Project, pr.Repository, pr.PullRequestId)))
            .ToList();

        return new PullRequestsResponse(profile.Id, freshness, window, openSummary, closedSummary, repositories, oldest,
            [.. projects], [.. choices.Select(choice => new RepositoryChoice(choice.Project, choice.Repository))]);
    }

    /// <summary>The pull request's page in Azure DevOps, from the profile's own base URL (never from server text).</summary>
    public static string PullRequestUrl(string baseUrl, string collection, string project, string repository, int pullRequestId)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        return $"{baseUrl.TrimEnd('/')}/{Uri.EscapeDataString(collection)}/{Uri.EscapeDataString(project)}/_git/{Uri.EscapeDataString(repository)}" +
            $"/pullrequest/{pullRequestId.ToString(CultureInfo.InvariantCulture)}";
    }

    private static List<double> HoursToComplete(IEnumerable<PullRequestRecord> completed) =>
        [.. completed.Where(pr => pr.ClosedDate is not null).Select(pr => Math.Max(0, (pr.ClosedDate!.Value - pr.CreatedDate).TotalHours)).Order()];

    private static double? Median(List<double> sorted) => sorted.Count == 0
        ? null
        : sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2;

    /// <summary>Nearest-rank percentile of a sorted list.</summary>
    private static double? Percentile(List<double> sorted, double share) =>
        sorted.Count == 0 ? null : sorted[Math.Max(0, (int)Math.Ceiling(share * sorted.Count) - 1)];
}
