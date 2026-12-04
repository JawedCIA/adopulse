using System.Buffers.Text;
using System.Globalization;
using System.Text;
using AdoPulse.Collector;
using AdoPulse.Collector.Jobs;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Ops;

/// <summary>GET /api/ops/tasks: every task the pipelines use (F-085), most used first.</summary>
public sealed record TasksResponse(
    Guid ConnectionId,
    IReadOnlyList<CollectionFreshness> Freshness,
    int RetentionDays,
    int PipelineCount,
    IReadOnlyList<TaskSummary> Tasks,
    IReadOnlyList<TaskPipeline> Pipelines);

/// <summary>A task by id: its latest name, how many pipelines use it, each major version in use, and when it was last seen.</summary>
public sealed record TaskSummary(Guid TaskId, string Name, int Pipelines, IReadOnlyList<TaskMajorVersion> Versions, DateTimeOffset LastSeen);

/// <summary>A major version (the version's first number) and how many pipelines use it.</summary>
public sealed record TaskMajorVersion(string Major, int Pipelines);

/// <summary>A pipeline whose tasks were read, for the pipeline picker.</summary>
public sealed record TaskPipeline(string Collection, string Project, int DefinitionId, string PipelineName);

/// <summary>GET /api/ops/tasks/usage: one row per pipeline and task version, paged.</summary>
public sealed record TaskUsageResponse(Guid ConnectionId, IReadOnlyList<TaskUsageRow> Rows, string? NextCursor);

public sealed record TaskUsageRow(
    string Collection, string Project, int DefinitionId, string PipelineName, Guid TaskId, string TaskName, string TaskVersion,
    int BuildId, string BuildNumber, DateTimeOffset FinishTime, string RunUrl);

/// <summary>Reads the tasks each pipeline uses (F-085) for the Tasks page.</summary>
public sealed class TaskUsageQueries(AdoPulseDbContext db, CollectorStatusQuery collector, IOptions<DatabaseOptions> database)
{
    public const int DefaultTop = 100;
    public const int MaxTop = 500;

    /// <summary>A position in the usage list: after this sort key (pipeline or task name) and row id.</summary>
    public sealed record Cursor(string Key, long Id)
    {
        public string Encode() => Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{Id.ToString(CultureInfo.InvariantCulture)}|{Key}"));

        /// <summary>Null when the text is not a cursor this endpoint wrote.</summary>
        public static Cursor? Decode(string text)
        {
            byte[] bytes;
            try
            {
                bytes = Base64Url.DecodeFromChars(text);
            }
            catch (FormatException)
            {
                return null;
            }
            var parts = Encoding.UTF8.GetString(bytes).Split('|', 2);
            return parts.Length == 2
                && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                && parts[1].Length <= 256
                ? new Cursor(parts[1], id)
                : null;
        }
    }

    public async Task<TasksResponse> TasksAsync(ConnectionProfile profile, IReadOnlyList<string> collections, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && status.Job == TaskUsageJob.JobName)
            .ToList();
        var freshness = collections
            .Select(collection => statuses.FirstOrDefault(status => status.Collection == collection))
            .Zip(collections, (status, collection) => new CollectionFreshness(collection, status?.LastSuccessAt, status?.State ?? "never"))
            .ToList();

        var rows = await db.TaskUsages.AsNoTracking()
            .Where(usage => usage.ProfileId == profile.Id && collections.Contains(usage.Collection))
            .Select(usage => new { usage.Collection, usage.Project, usage.DefinitionId, usage.DefinitionName, usage.TaskId, usage.TaskName, usage.TaskVersion, usage.FinishTime })
            .ToListAsync(cancellationToken);

        var tasks = rows
            .GroupBy(row => row.TaskId)
            .Select(group => new TaskSummary(
                group.Key,
                group.OrderByDescending(row => row.FinishTime).First().TaskName,
                group.Select(row => (row.Collection, row.Project, row.DefinitionId)).Distinct().Count(),
                [.. group
                    .GroupBy(row => Major(row.TaskVersion))
                    .Select(major => new TaskMajorVersion(major.Key, major.Select(row => (row.Collection, row.Project, row.DefinitionId)).Distinct().Count()))
                    .OrderByDescending(major => int.TryParse(major.Major, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : -1)
                    .ThenBy(major => major.Major, StringComparer.Ordinal)],
                group.Max(row => row.FinishTime)))
            .OrderByDescending(task => task.Pipelines).ThenBy(task => task.Name, StringComparer.OrdinalIgnoreCase).ThenBy(task => task.TaskId)
            .ToList();
        var pipelines = rows
            .GroupBy(row => (row.Collection, row.Project, row.DefinitionId))
            .Select(group => new TaskPipeline(group.Key.Collection, group.Key.Project, group.Key.DefinitionId, group.OrderByDescending(row => row.FinishTime).First().DefinitionName))
            .OrderBy(pipeline => pipeline.PipelineName, StringComparer.OrdinalIgnoreCase).ThenBy(pipeline => pipeline.Project, StringComparer.OrdinalIgnoreCase)
            .ThenBy(pipeline => pipeline.Collection, StringComparer.Ordinal).ThenBy(pipeline => pipeline.DefinitionId)
            .ToList();

        return new TasksResponse(profile.Id, freshness, database.Value.Retention.CompletedBuildDays, pipelines.Count, tasks, pipelines);
    }

    /// <summary>
    /// The rows for one task (by pipeline name) or one pipeline (by task name), or all of them (by pipeline name), then by
    /// row id; names compare as stored, ordinally.
    /// </summary>
    public async Task<TaskUsageResponse> UsageAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, Guid? taskId, int? definitionId, int top, Cursor? after,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var query = db.TaskUsages.AsNoTracking()
            .Where(usage => usage.ProfileId == profile.Id && collections.Contains(usage.Collection));
        if (taskId is { } task)
        {
            query = query.Where(usage => usage.TaskId == task);
        }
        if (definitionId is { } definition)
        {
            query = query.Where(usage => usage.DefinitionId == definition);
        }
        var byTaskName = definitionId is not null && taskId is null;
        if (after is not null)
        {
            var (key, id) = (after.Key, after.Id);
            // EF Core turns string.Compare into the database's own comparison (binary, so ordinal, in SQLite), the same
            // one the ORDER BY below uses; a StringComparison overload would not translate.
#pragma warning disable CA1309
            query = byTaskName
                ? query.Where(usage => string.Compare(usage.TaskName, key) > 0 || (usage.TaskName == key && usage.Id > id))
                : query.Where(usage => string.Compare(usage.DefinitionName, key) > 0 || (usage.DefinitionName == key && usage.Id > id));
#pragma warning restore CA1309
        }
        var ordered = byTaskName
            ? query.OrderBy(usage => usage.TaskName).ThenBy(usage => usage.Id)
            : query.OrderBy(usage => usage.DefinitionName).ThenBy(usage => usage.Id);
        var page = await ordered.Take(top + 1).ToListAsync(cancellationToken);

        var rows = page.Take(top).Select(usage => new TaskUsageRow(
            usage.Collection, usage.Project, usage.DefinitionId, usage.DefinitionName, usage.TaskId, usage.TaskName, usage.TaskVersion,
            usage.BuildId, usage.BuildNumber, usage.FinishTime, PipelineQueries.RunUrl(profile.BaseUrl, usage.Collection, usage.Project, usage.BuildId)))
            .ToList();
        var last = page.Count > top ? page[top - 1] : null;
        var next = last is null ? null : new Cursor(byTaskName ? last.TaskName : last.DefinitionName, last.Id).Encode();
        return new TaskUsageResponse(profile.Id, rows, next);
    }

    /// <summary>The version's first number ("2" of "2.247.1"); the whole text when it has no dot.</summary>
    public static string Major(string version)
    {
        ArgumentNullException.ThrowIfNull(version);
        var dot = version.IndexOf('.', StringComparison.Ordinal);
        return dot < 0 ? version : version[..dot];
    }
}
