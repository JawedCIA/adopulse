using System.Globalization;
using AdoPulse.AzureDevOps;
using AdoPulse.AzureDevOps.Dtos;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// Who was active (F-050), per project, from documented 7.0 reads: work items changed (WIQL on System.ChangedDate,
/// then each item's System.ChangedBy, its last changer), builds completed (Builds - List in finish order from
/// minTime, counted at their queue time, by requestedFor), open pull requests created (createdBy), and pushes (Pushes -
/// List per repository from searchCriteria.fromDate, by pushedBy). Each kind keeps its own position, so a failed read
/// skips only that kind for that run; the first run looks back <see cref="LookBack"/>. At most
/// <see cref="UsageJobSettings.MaxItemsPerRun"/> items per kind per project per run, and work items and builds
/// continue next run from where they stopped. A run stops starting reads at <see cref="TimeShare"/> of the run time
/// limit and succeeds. Counts are added per person, hour, and kind; only the person's id, display name, and account
/// are kept. The item count is the activities counted.
/// </summary>
public sealed class UsageJob(IOptions<CollectorOptions> options, TimeProvider time) : ICollectorJob
{
    public const string JobName = "usage";

    public const double TimeShare = 0.75;

    public static readonly TimeSpan LookBack = TimeSpan.FromDays(30);

    private const int PageSize = 100;

    private sealed record Seen(string Project, DateTimeOffset At, string Kind, IdentityRef Person);

    public string Name => JobName;

    public JobSettings Settings => options.Value.Jobs.Usage;

    public string? SkipReason(ConnectionProfile profile) => null;

    public async Task<int> RunAsync(CollectorJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var projects = new List<string>();
        await foreach (var project in context.Client.GetProjectsAsync(context.Collection, 200, cancellationToken))
        {
            if (!string.IsNullOrEmpty(project.Name))
            {
                projects.Add(project.Name);
            }
        }
        var started = time.GetTimestamp();
        var allowed = TimeSpan.FromSeconds(options.Value.RunTimeoutSeconds * TimeShare);
        bool OutOfTime() => time.GetElapsedTime(started) >= allowed;

        var counted = 0;
        foreach (var project in projects)
        {
            foreach (var kind in UserActivity.Kinds)
            {
                if (OutOfTime())
                {
                    return counted;
                }
                var scan = await ScanAsync(context, project, kind, cancellationToken);
                List<Seen> seen;
                DateTimeOffset next;
                try
                {
                    (seen, next) = kind switch
                    {
                        UserActivity.WorkItem => await WorkItemsAsync(context, project, scan.Since, cancellationToken),
                        UserActivity.Build => await BuildsAsync(context, project, scan.Since, cancellationToken),
                        UserActivity.PullRequest => await PullRequestsAsync(context, project, scan.Since, cancellationToken),
                        _ => await PushesAsync(context, project, scan.Since, OutOfTime, cancellationToken),
                    };
                }
                catch (AdoException)
                {
                    // That kind is skipped this run; its position stays, so nothing is lost.
                    continue;
                }
                counted += await AddAsync(context, seen, cancellationToken);
                scan.Since = next;
                if (next >= context.Now)
                {
                    scan.ReadAt = context.Now;
                }
                await context.Db.SaveChangesAsync(cancellationToken);
            }
        }
        return counted;
    }

    private int Cap => options.Value.Jobs.Usage.MaxItemsPerRun;

    private static async Task<UsageScan> ScanAsync(CollectorJobContext context, string project, string kind, CancellationToken cancellationToken)
    {
        var scan = await context.Db.UsageScans.SingleOrDefaultAsync(candidate => candidate.ProfileId == context.Profile.Id
            && candidate.Collection == context.Collection && candidate.Project == project && candidate.Kind == kind, cancellationToken);
        if (scan is null)
        {
            scan = new UsageScan
            {
                ProfileId = context.Profile.Id,
                Collection = context.Collection,
                Project = Truncate(project, 256),
                Kind = kind,
                Since = context.Now - LookBack,
            };
            context.Db.UsageScans.Add(scan);
            await context.Db.SaveChangesAsync(cancellationToken);
        }
        return scan;
    }

    /// <summary>Work items changed from <paramref name="since"/>, oldest change first; a capped read continues after the last change read.</summary>
    private async Task<(List<Seen>, DateTimeOffset)> WorkItemsAsync(CollectorJobContext context, string project, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var from = since.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        var ids = await context.Client.QueryWiqlAsync(context.Collection, project,
            "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project " +
            $"AND [System.ChangedDate] >= '{from}' ORDER BY [System.ChangedDate], [System.Id]",
            Cap, timePrecision: true, cancellationToken);
        var seen = new List<Seen>();
        var last = since;
        foreach (var batch in ids.Chunk(AdoClient.MaxWorkItemsPerRead))
        {
            foreach (var item in await context.Client.GetWorkItemsAsync(context.Collection, batch, ["System.ChangedBy", "System.ChangedDate"], cancellationToken))
            {
                if (item.Fields is null || !item.Fields.TryGetValue("System.ChangedDate", out var date)
                    || !DateTimeOffset.TryParse(date.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var changed))
                {
                    continue;
                }
                last = changed > last ? changed : last;
                if (item.Fields.TryGetValue("System.ChangedBy", out var by) && IdentityRef.From(by) is { } person)
                {
                    seen.Add(new Seen(project, changed, UserActivity.WorkItem, person));
                }
            }
        }
        return (seen, ids.Count >= Cap ? last.AddMilliseconds(1) : context.Now);
    }

    /// <summary>Builds completed from <paramref name="since"/>, in finish order; a capped read continues after the last finish read.</summary>
    private async Task<(List<Seen>, DateTimeOffset)> BuildsAsync(CollectorJobContext context, string project, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var seen = new List<Seen>();
        var read = 0;
        var last = since;
        await foreach (var build in context.Client.GetBuildsAsync(context.Collection, project, BuildStatus.Completed, since, PageSize, cancellationToken))
        {
            read++;
            last = build.FinishTime is { } finished && finished > last ? finished : last;
            if (build.RequestedFor is { } person)
            {
                seen.Add(new Seen(project, build.QueueTime ?? build.FinishTime ?? since, UserActivity.Build, person));
            }
            if (read >= Cap)
            {
                return (seen, last.AddMilliseconds(1));
            }
        }
        return (seen, context.Now);
    }

    /// <summary>
    /// Open pull requests created from <paramref name="since"/>. Learn states no order for this list, so every page of
    /// open ones is read (up to the cap); one opened and closed between two runs is not seen.
    /// </summary>
    private async Task<(List<Seen>, DateTimeOffset)> PullRequestsAsync(CollectorJobContext context, string project, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var seen = new List<Seen>();
        for (var skip = 0; skip < Cap; skip += PageSize)
        {
            var page = await context.Client.GetPullRequestsAsync(context.Collection, project, "active", PageSize, skip, cancellationToken);
            seen.AddRange(page.Where(pr => pr.CreationDate >= since && pr.CreatedBy is not null)
                .Select(pr => new Seen(project, pr.CreationDate!.Value, UserActivity.PullRequest, pr.CreatedBy!)));
            if (page.Count < PageSize)
            {
                break;
            }
        }
        return (seen, context.Now);
    }

    /// <summary>Pushes from <paramref name="since"/> in every repository of the project, page by page.</summary>
    private async Task<(List<Seen>, DateTimeOffset)> PushesAsync(
        CollectorJobContext context, string project, DateTimeOffset since, Func<bool> outOfTime, CancellationToken cancellationToken)
    {
        var seen = new List<Seen>();
        foreach (var repository in await context.Client.GetRepositoriesAsync(context.Collection, project, cancellationToken))
        {
            for (var skip = 0; skip < Cap; skip += PageSize)
            {
                var page = await context.Client.GetPushesAsync(context.Collection, project, repository.Id, since, PageSize, skip, cancellationToken);
                seen.AddRange(page.Where(push => push.PushedBy is not null && push.Date >= since)
                    .Select(push => new Seen(project, push.Date, UserActivity.Push, push.PushedBy!)));
                if (page.Count < PageSize)
                {
                    break;
                }
            }
            if (outOfTime())
            {
                // Unfinished: read every repository again next run from the same time.
                throw new AdoException(AdoErrorKind.Timeout, "Out of time.");
            }
        }
        return (seen, context.Now);
    }

    /// <summary>Adds the activity to the stored hours, one row per person, hour, and kind.</summary>
    private static async Task<int> AddAsync(CollectorJobContext context, List<Seen> seen, CancellationToken cancellationToken)
    {
        var groups = seen
            .Where(item => !string.IsNullOrEmpty(item.Person.Id))
            .GroupBy(item => (item.Project, Hour: HourOf(item.At), item.Kind, PersonId: item.Person.Id!))
            .ToList();
        foreach (var group in groups)
        {
            var person = group.First().Person;
            var stored = await context.Db.UserActivities.SingleOrDefaultAsync(row => row.ProfileId == context.Profile.Id
                && row.Collection == context.Collection && row.Project == group.Key.Project && row.Hour == group.Key.Hour
                && row.Kind == group.Key.Kind && row.PersonId == group.Key.PersonId, cancellationToken);
            if (stored is null)
            {
                context.Db.UserActivities.Add(new UserActivity
                {
                    ProfileId = context.Profile.Id,
                    Collection = context.Collection,
                    Project = Truncate(group.Key.Project, 256),
                    Hour = group.Key.Hour,
                    Kind = group.Key.Kind,
                    PersonId = Truncate(group.Key.PersonId, 64),
                    DisplayName = Truncate(person.DisplayName ?? "", 256),
                    Account = Truncate(person.UniqueName ?? "", 256),
                    Count = group.Count(),
                });
            }
            else
            {
                stored.Count += group.Count();
                stored.DisplayName = Truncate(person.DisplayName ?? stored.DisplayName, 256);
            }
        }
        return groups.Sum(group => group.Count());
    }

    private static DateTimeOffset HourOf(DateTimeOffset at)
    {
        var utc = at.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, TimeSpan.Zero);
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}
