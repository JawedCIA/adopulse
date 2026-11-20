using System.Globalization;
using AdoPulse.Api.Ops;
using AdoPulse.Collector;
using AdoPulse.Collector.Jobs;
using AdoPulse.Core.Files;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Insights;

/// <summary>Reads recently attached files (F-041) and their real types (F-045) for the Attachments page.</summary>
public sealed class AttachmentQueries(AdoPulseDbContext db, CollectorStatusQuery collector, TimeProvider time)
{
    public const string DefaultWindow = "7d";

    /// <summary>How many work items the recent list holds, and how many files each shows.</summary>
    public const int RecentListed = 50;
    public const int FilesListed = 3;

    public static readonly IReadOnlyDictionary<string, int> Windows = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["7d"] = 7,
        ["30d"] = 30,
    };

    public async Task<AttachmentsResponse> AttachmentsAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, string window, string? project, bool testCasesOnly, bool mismatchesOnly,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var days = Windows[window];
        var now = time.GetUtcNow();
        var since = now.AddDays(-days);
        var firstDay = now.UtcDateTime.Date.AddDays(-(days - 1));
        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && status.Job == AttachmentsJob.JobName)
            .ToList();

        var freshness = new List<CollectionFreshness>();
        var projects = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<AttachmentRecord>();
        foreach (var collection in collections)
        {
            var scans = await db.AttachmentScans.AsNoTracking()
                .Where(scan => scan.ProfileId == profile.Id && scan.Collection == collection)
                .ToListAsync(cancellationToken);
            var status = statuses.FirstOrDefault(candidate => candidate.Collection == collection);
            freshness.Add(new CollectionFreshness(collection, scans.Max(scan => scan.ReadAt), status?.State ?? "never"));
            projects.UnionWith(scans.Select(scan => scan.Project));

            var rows = await db.AttachmentRecords.AsNoTracking()
                .Where(attachment => attachment.ProfileId == profile.Id && attachment.Collection == collection && attachment.AttachedDate >= since)
                .ToListAsync(cancellationToken);
            projects.UnionWith(rows.Select(row => row.Project));
            // Project names compare without regard to case, as Azure DevOps does.
            files.AddRange(rows.Where(row =>
                (string.IsNullOrEmpty(project) || string.Equals(row.Project, project, StringComparison.OrdinalIgnoreCase))
                && (!testCasesOnly || row.IsTestCase)
                && (!mismatchesOnly || row.NameMismatch)));
        }

        var byWorkItem = files.GroupBy(file => (file.Collection, file.WorkItemId)).ToList();
        var summary = new AttachmentSummary(files.Count, files.Sum(file => file.Size), byWorkItem.Count,
            byWorkItem.Count(group => group.Any(file => file.IsTestCase)),
            files.Count(file => file.NameMismatch), files.Count(file => file.RealType is null));
        var types = files
            .GroupBy(file => (file.Type, file.IsTestCase))
            .Select(group => new AttachmentsByType(group.Key.Type, group.Key.IsTestCase, group.Count(), group.Sum(file => file.Size)))
            .OrderByDescending(item => item.IsTestCase).ThenByDescending(item => item.Attachments).ThenBy(item => item.Type, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var perDay = files.ToLookup(file => file.AttachedDate.UtcDateTime.Date);
        var daily = Enumerable.Range(0, days)
            .Select(offset => firstDay.AddDays(offset))
            .Select(day => new AttachmentsByDay(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), perDay[day].Count(), perDay[day].Sum(file => file.Size)))
            .ToList();
        var recent = byWorkItem
            .Select(group =>
            {
                var newest = group.OrderByDescending(file => file.AttachedDate).ToList();
                var latest = newest[0];
                var listed = newest.OrderByDescending(file => file.NameMismatch).Take(FilesListed).Select(Describe);
                return new RecentAttachments(latest.Collection, latest.Project, latest.WorkItemId, latest.Type, latest.IsTestCase, latest.Title,
                    newest.Count, newest.Sum(file => file.Size), newest.Count(file => file.NameMismatch), latest.AttachedDate, [.. listed],
                    WorkItemUrl(profile.BaseUrl, latest.Collection, latest.Project, latest.WorkItemId));
            })
            .OrderByDescending(item => item.LastAttached).ThenByDescending(item => item.WorkItemId)
            .Take(RecentListed)
            .ToList();

        return new AttachmentsResponse(profile.Id, freshness, window, summary, types, daily, recent, [.. projects]);
    }

    /// <summary>A file with its real type and, when its name does not fit, why (worded from the stored type, F-045).</summary>
    private static AttachedFile Describe(AttachmentRecord file) => new(
        file.FileName,
        file.RealType,
        file.RealType is { } type ? FileTypes.Describe(type) : null,
        file.NameMismatch && file.RealType is { } real ? FileSignature.Mismatch(file.FileName, real) : null);

    /// <summary>The work item's page in Azure DevOps, from the profile's own base URL (never from server text).</summary>
    public static string WorkItemUrl(string baseUrl, string collection, string project, int workItemId)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        return $"{baseUrl.TrimEnd('/')}/{Uri.EscapeDataString(collection)}/{Uri.EscapeDataString(project)}/_workitems/edit/{workItemId.ToString(CultureInfo.InvariantCulture)}";
    }
}
