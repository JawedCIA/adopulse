using System.Globalization;
using System.Text.Json;
using AdoPulse.AzureDevOps;
using AdoPulse.AzureDevOps.Dtos;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// Recently attached files (F-041), per project. Work items with attachments changed since the last run (the first
/// run looks back <see cref="LookBack"/>) are found by id-keyset WIQL and read 200 at a time with their relations;
/// each <c>AttachedFile</c> relation attached within <see cref="LookBack"/> is stored once, keyed by the GUID in its
/// url. Whether a work item is a test case comes from its type's reference name, so no type names are assumed. At
/// most <see cref="AttachmentsJobSettings.MaxWorkItemsPerRun"/> work items are read per project per run; an unfinished
/// read continues next run from the last id reached. A run stops starting reads at <see cref="TimeShare"/> of the run
/// time limit and succeeds. The item count is work items read.
/// </summary>
public sealed class AttachmentsJob(IOptions<CollectorOptions> options, TimeProvider time) : ICollectorJob
{
    public const string JobName = "attachments";

    public const double TimeShare = 0.75;

    public const string TestCaseReferenceName = "Microsoft.VSTS.WorkItemTypes.TestCase";

    /// <summary>How far back attachments are kept from the first run on.</summary>
    public static readonly TimeSpan LookBack = TimeSpan.FromDays(30);

    /// <summary>Changed items are read from a little before the last run, so a change saved meanwhile is not missed.</summary>
    public static readonly TimeSpan Overlap = TimeSpan.FromMinutes(2);

    private const int MaxIdsPerQuery = 20_000;
    private const string AttachedFile = "AttachedFile";

    public string Name => JobName;

    public JobSettings Settings => options.Value.Jobs.Attachments;

    public string? SkipReason(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.ProbeAreas.FirstOrDefault(area => area.Area == "workItems")?.Status switch
        {
            "notPermitted" => "Work items are not permitted for this account (from the last Test connection).",
            "notAvailable" => "Work items are not available on this server (from the last Test connection).",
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
            read += await ReadProjectAsync(context, project, outOfTime, cancellationToken);
        }
        return read;
    }

    private async Task<int> ReadProjectAsync(CollectorJobContext context, string project, Func<bool> outOfTime, CancellationToken cancellationToken)
    {
        var scan = await context.Db.AttachmentScans.SingleOrDefaultAsync(
            candidate => candidate.ProfileId == context.Profile.Id && candidate.Collection == context.Collection && candidate.Project == project,
            cancellationToken);
        if (scan is null)
        {
            scan = new AttachmentScan
            {
                ProfileId = context.Profile.Id,
                Collection = context.Collection,
                Project = Truncate(project, 256),
                ChangedSince = context.Now - LookBack,
            };
            context.Db.AttachmentScans.Add(scan);
            await context.Db.SaveChangesAsync(cancellationToken);
        }

        var testCaseTypes = (await context.Client.GetWorkItemTypesAsync(context.Collection, project, cancellationToken))
            .Where(type => type.ReferenceName == TestCaseReferenceName && !string.IsNullOrEmpty(type.Name))
            .Select(type => type.Name!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var cutoff = context.Now - LookBack;
        var since = scan.ChangedSince.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        var budget = options.Value.Jobs.Attachments.MaxWorkItemsPerRun;
        var read = 0;
        while (true)
        {
            if (budget <= 0 || outOfTime())
            {
                // Unfinished: the next run continues after the position reached, from the same time.
                await context.Db.SaveChangesAsync(cancellationToken);
                return read;
            }
            var top = Math.Min(MaxIdsPerQuery, budget);
            var ids = await context.Client.QueryWiqlAsync(context.Collection, project,
                "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.AttachedFileCount] > 0 " +
                $"AND [System.ChangedDate] >= '{since}' AND [System.Id] > {scan.Position.ToString(CultureInfo.InvariantCulture)} ORDER BY [System.Id]",
                top, timePrecision: true, cancellationToken);
            foreach (var batch in ids.Chunk(AdoClient.MaxWorkItemsPerRead))
            {
                if (outOfTime())
                {
                    await context.Db.SaveChangesAsync(cancellationToken);
                    return read;
                }
                var items = await context.Client.GetWorkItemsWithRelationsAsync(context.Collection, batch, cancellationToken);
                await StoreAsync(context, project, items, testCaseTypes, cutoff, cancellationToken);
                scan.Position = batch.Max();
                read += batch.Length;
                budget -= batch.Length;
                await context.Db.SaveChangesAsync(cancellationToken);
            }
            if (ids.Count < top)
            {
                // Everything changed since then is read: the next run starts from (a little before) this one.
                scan.ChangedSince = context.Now - Overlap;
                scan.Position = 0;
                scan.ReadAt = context.Now;
                await context.Db.SaveChangesAsync(cancellationToken);
                return read;
            }
        }
    }

    private static async Task StoreAsync(
        CollectorJobContext context, string project, IReadOnlyList<WorkItem> items, HashSet<string> testCaseTypes, DateTimeOffset cutoff,
        CancellationToken cancellationToken)
    {
        var found = new List<AttachmentRecord>();
        foreach (var item in items)
        {
            var type = Text(item, "System.WorkItemType") ?? "";
            var title = Text(item, "System.Title") ?? "";
            foreach (var relation in item.Relations ?? [])
            {
                if (relation.Rel != AttachedFile || Key(relation.Url) is not { } key || relation.Attributes is not { } attributes
                    || !attributes.TryGetValue("authorizedDate", out var dateValue) || dateValue.ValueKind != JsonValueKind.String
                    || !DateTimeOffset.TryParse(dateValue.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var attached)
                    || attached < cutoff)
                {
                    continue;
                }
                found.Add(new AttachmentRecord
                {
                    ProfileId = context.Profile.Id,
                    Collection = context.Collection,
                    AttachmentKey = key,
                    WorkItemId = item.Id,
                    Project = Truncate(project, 256),
                    Type = Truncate(type, 256),
                    IsTestCase = testCaseTypes.Contains(type),
                    Title = Truncate(title, 200),
                    FileName = Truncate(attributes.TryGetValue("name", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString() ?? "" : "", 200),
                    Size = attributes.TryGetValue("resourceSize", out var size) && size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out var bytes) ? Math.Max(0, bytes) : 0,
                    AttachedDate = attached,
                });
            }
        }
        var keys = found.Select(attachment => attachment.AttachmentKey).ToList();
        var known = (await context.Db.AttachmentRecords
            .Where(attachment => attachment.ProfileId == context.Profile.Id && attachment.Collection == context.Collection && keys.Contains(attachment.AttachmentKey))
            .Select(attachment => attachment.AttachmentKey)
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        context.Db.AttachmentRecords.AddRange(found.Where(attachment => known.Add(attachment.AttachmentKey)));
    }

    /// <summary>The attachment's GUID: the last segment of its relation url.</summary>
    private static string? Key(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && Guid.TryParse(uri.Segments[^1].TrimEnd('/'), out var id) ? id.ToString("D") : null;

    private static string? Text(WorkItem item, string field) =>
        item.Fields is not null && item.Fields.TryGetValue(field, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}
