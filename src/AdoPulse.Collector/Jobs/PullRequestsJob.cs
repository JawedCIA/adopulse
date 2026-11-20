using AdoPulse.AzureDevOps;
using AdoPulse.AzureDevOps.Dtos;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// Pull requests (F-043), per project. Each run reads every active pull request (Get Pull Requests By Project,
/// pages of 100 by <c>$skip</c>: api-version 7.0 has no time filter), and reads each one that left the open set
/// by id to learn how it ended (one that is gone is dropped). Abandoned and then completed pull requests are read newest
/// first: new ones from the top until a page holds only known ones, then any unfinished backlog from where it
/// stopped, back to <see cref="LookBack"/> before the first run; at most <see cref="PullRequestsJobSettings.MaxClosedPerRun"/>
/// (newly stored) per project per run. Stored: id, repository, target branch, status, draft, dates, merge status, title (at most
/// 200 characters), and the review state as counts; never who wrote or reviewed it. A run stops starting reads at
/// <see cref="TimeShare"/> of the run time limit and succeeds. The item count is pull requests read.
/// </summary>
public sealed class PullRequestsJob(IOptions<CollectorOptions> options, TimeProvider time) : ICollectorJob
{
    public const string JobName = "pullRequests";

    public const double TimeShare = 0.75;

    public const int PageSize = 100;

    /// <summary>How far back the first run keeps closed pull requests.</summary>
    public static readonly TimeSpan LookBack = TimeSpan.FromDays(30);

    private const string Active = "active";
    // Abandoned first: they are fewer, so a long backlog of completed ones cannot starve them.
    private static readonly string[] _closedStatuses = ["abandoned", "completed"];

    public string Name => JobName;

    public JobSettings Settings => options.Value.Jobs.PullRequests;

    public string? SkipReason(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.ProbeAreas.FirstOrDefault(area => area.Area == "git")?.Status switch
        {
            "notPermitted" => "Pull requests are not permitted for this account (from the last Test connection).",
            "notAvailable" => "Pull requests are not available on this server (from the last Test connection).",
            _ => null,
        };
    }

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
        var outOfTime = () => time.GetElapsedTime(started) >= allowed;

        var read = 0;
        foreach (var project in projects)
        {
            if (outOfTime())
            {
                break;
            }
            var scan = await ScanAsync(context, project, cancellationToken);
            read += await ReadOpenAsync(context, project, scan, outOfTime, cancellationToken);
            var budget = options.Value.Jobs.PullRequests.MaxClosedPerRun;
            foreach (var status in _closedStatuses)
            {
                var (count, left) = await ReadClosedAsync(context, project, scan, status, budget, outOfTime, cancellationToken);
                read += count;
                budget = left;
            }
        }
        return read;
    }

    private static async Task<PullRequestScan> ScanAsync(CollectorJobContext context, string project, CancellationToken cancellationToken)
    {
        var scan = await context.Db.PullRequestScans.SingleOrDefaultAsync(
            candidate => candidate.ProfileId == context.Profile.Id && candidate.Collection == context.Collection && candidate.Project == project,
            cancellationToken);
        if (scan is null)
        {
            scan = new PullRequestScan
            {
                ProfileId = context.Profile.Id,
                Collection = context.Collection,
                Project = Truncate(project, 256),
                ClosedReadThrough = context.Now - LookBack,
            };
            context.Db.PullRequestScans.Add(scan);
            await context.Db.SaveChangesAsync(cancellationToken);
        }
        return scan;
    }

    /// <summary>Every active pull request; then each stored as active that is no longer listed is read by id.</summary>
    private static async Task<int> ReadOpenAsync(
        CollectorJobContext context, string project, PullRequestScan scan, Func<bool> outOfTime, CancellationToken cancellationToken)
    {
        var seen = new HashSet<int>();
        var read = 0;
        for (var skip = 0; ; skip += PageSize)
        {
            if (outOfTime())
            {
                // The open set was not read to its end: nothing is taken as having left it.
                return read;
            }
            var page = await context.Client.GetPullRequestsAsync(context.Collection, project, Active, PageSize, skip, cancellationToken);
            await StoreAsync(context, project, page, cancellationToken);
            seen.UnionWith(page.Select(pr => pr.PullRequestId));
            read += page.Count;
            if (page.Count < PageSize)
            {
                break;
            }
        }

        var left = await context.Db.PullRequestRecords
            .Where(pr => pr.ProfileId == context.Profile.Id && pr.Collection == context.Collection && pr.Project == project && pr.Status == Active)
            .Select(pr => pr.PullRequestId)
            .ToListAsync(cancellationToken);
        foreach (var id in left.Where(id => !seen.Contains(id)))
        {
            if (outOfTime())
            {
                break;
            }
            try
            {
                var pullRequest = await context.Client.GetPullRequestAsync(context.Collection, project, id, cancellationToken);
                await StoreAsync(context, project, [pullRequest], cancellationToken);
                read++;
            }
            catch (AdoException error) when (error.Kind == AdoErrorKind.NotFound)
            {
                // Deleted: it no longer counts anywhere.
                await context.Db.PullRequestRecords
                    .Where(pr => pr.ProfileId == context.Profile.Id && pr.Collection == context.Collection && pr.PullRequestId == id)
                    .ExecuteDeleteAsync(cancellationToken);
            }
        }
        scan.ReadAt = context.Now;
        await context.Db.SaveChangesAsync(cancellationToken);
        return read;
    }

    /// <summary>
    /// New closed pull requests from the top until a page holds only known ones; then the backlog from where it
    /// stopped (shifted by the new ones, re-reading one page), until the look-back, the end, the budget, or time.
    /// </summary>
    private static async Task<(int Read, int Left)> ReadClosedAsync(
        CollectorJobContext context, string project, PullRequestScan scan, string status, int budget, Func<bool> outOfTime,
        CancellationToken cancellationToken)
    {
        var read = 0;
        var skip = 0;
        var fresh = 0;
        var backlog = status == "completed" ? scan.CompletedBacklogSkip : scan.AbandonedBacklogSkip;
        var firstRun = await context.Db.PullRequestRecords.AnyAsync(
            pr => pr.ProfileId == context.Profile.Id && pr.Collection == context.Collection && pr.Project == project && pr.Status == status,
            cancellationToken) is false && backlog is null;
        var inBacklog = false;
        while (true)
        {
            if (budget <= 0 || outOfTime())
            {
                SetBacklog(scan, status, skip);
                break;
            }
            var page = await context.Client.GetPullRequestsAsync(context.Collection, project, status, PageSize, skip, cancellationToken);
            read += page.Count;
            var kept = page.Where(pr => pr.ClosedDate is { } closed && closed >= scan.ClosedReadThrough).ToList();
            var added = await StoreAsync(context, project, kept, cancellationToken);
            // The cap counts pull requests newly stored: the top page and the backlog's overlap page are known ones.
            budget -= added;
            if (!inBacklog)
            {
                fresh += added;
            }
            var ended = page.Count < PageSize || (page.Count > 0 && kept.Count == 0);
            if (ended)
            {
                SetBacklog(scan, status, null);
                break;
            }
            if (!inBacklog && !firstRun && added == 0)
            {
                // A page of only known ones: the new ones are read. Continue an unfinished backlog, if any.
                if (backlog is not { } resume)
                {
                    break;
                }
                inBacklog = true;
                skip = Math.Max(skip + PageSize, resume + fresh - PageSize);
                continue;
            }
            skip += PageSize;
        }
        await context.Db.SaveChangesAsync(cancellationToken);
        return (read, budget);
    }

    private static void SetBacklog(PullRequestScan scan, string status, int? skip)
    {
        if (status == "completed")
        {
            scan.CompletedBacklogSkip = skip;
        }
        else
        {
            scan.AbandonedBacklogSkip = skip;
        }
    }

    /// <summary>Adds or updates the pull requests; returns how many were not stored before (or changed status).</summary>
    private static async Task<int> StoreAsync(CollectorJobContext context, string project, IReadOnlyList<GitPullRequest> pullRequests, CancellationToken cancellationToken)
    {
        var valid = pullRequests.Where(pr => pr.CreationDate is not null && !string.IsNullOrEmpty(pr.Status)).DistinctBy(pr => pr.PullRequestId).ToList();
        if (valid.Count == 0)
        {
            return 0;
        }
        var ids = valid.Select(pr => pr.PullRequestId).ToList();
        var existing = await context.Db.PullRequestRecords
            .Where(pr => pr.ProfileId == context.Profile.Id && pr.Collection == context.Collection && ids.Contains(pr.PullRequestId))
            .ToDictionaryAsync(pr => pr.PullRequestId, cancellationToken);
        var added = 0;
        foreach (var pr in valid)
        {
            var votes = pr.Reviewers ?? [];
            if (!existing.TryGetValue(pr.PullRequestId, out var record))
            {
                record = new PullRequestRecord
                {
                    ProfileId = context.Profile.Id,
                    Collection = context.Collection,
                    PullRequestId = pr.PullRequestId,
                    Project = "",
                    Repository = "",
                    TargetBranch = "",
                    Status = "",
                    Title = "",
                    MergeStatus = "",
                };
                context.Db.PullRequestRecords.Add(record);
                added++;
            }
            else if (record.Status != pr.Status)
            {
                added++;
            }
            record.Project = Truncate(project, 256);
            record.Repository = Truncate(pr.Repository?.Name ?? "", 256);
            record.TargetBranch = Truncate(pr.TargetRefName ?? "", 256);
            record.Status = Truncate(pr.Status!, 16);
            record.Title = Truncate(pr.Title ?? "", 200);
            record.IsDraft = pr.IsDraft;
            record.MergeStatus = Truncate(pr.MergeStatus ?? "", 32);
            record.CreatedDate = pr.CreationDate!.Value;
            record.ClosedDate = pr.Status == Active ? null : pr.ClosedDate;
            record.Approvals = votes.Count(vote => vote.Vote is 10 or 5);
            record.Rejections = votes.Count(vote => vote.Vote == -10);
            record.WaitingForAuthor = votes.Count(vote => vote.Vote == -5);
            record.RequiredWithoutVote = votes.Count(vote => vote.IsRequired && vote.Vote == 0);
            record.SeenAt = context.Now;
        }
        await context.Db.SaveChangesAsync(cancellationToken);
        return added;
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}
