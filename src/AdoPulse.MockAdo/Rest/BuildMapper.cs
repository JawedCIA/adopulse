using System.Globalization;
using System.Text.Json;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Rest;

/// <summary>
/// Turns builds, definitions, and timelines into the REST shapes. Values the reference does not pin down
/// (URL and URI formats, queue ids, branch, priority, reasons, path, quality, record names) are listed under
/// Open questions in docs/MOCK-ADO.md.
/// </summary>
public static class BuildMapper
{
    public const string SourceBranch = "refs/heads/main";
    public const string Priority = "normal";
    public const string DefinitionPath = "\\";
    public const string DefinitionType = "build";
    public const string QueueStatus = "enabled";
    public const string Quality = "definition";
    public const int DefinitionRevision = 1;

    private const long DetailsSalt = 0x6465_7461_696C; // "detail"

    public static Build Build(BuildState build, BuildScope scope)
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(scope);

        var (reason, sourceVersion) = Details(build);
        var plan = new TaskOrchestrationPlanReference(build.PlanId);
        return new(build.Id, build.BuildNumber, Status(build.Status), ResultName(build), build.QueueTime,
            build.StartTime, build.FinishTime,
            string.Create(CultureInfo.InvariantCulture, $"{scope.ProjectApis}/build/builds/{build.Id}"),
            string.Create(CultureInfo.InvariantCulture, $"vstfs:///Build/Build/{build.Id}"),
            new DefinitionReference(build.DefinitionId, build.DefinitionName, DefinitionUrl(scope, build.DefinitionId),
                DefinitionUri(build.DefinitionId), DefinitionPath, DefinitionType, QueueStatus, DefinitionRevision, Project(scope)),
            Project(scope), Queue(scope, build.PoolId), Priority, reason, SourceBranch, sourceVersion, plan, [plan],
            build.FinishTime ?? build.StartTime ?? build.QueueTime,
            // F-050: one of the mock's users, the same identity they have in work items, pull requests, and pushes.
            Routes.GitRoutes.Identity(1 + (build.Id % Simulation.WorkItemFactory.UserCount), scope.BaseUrl, scope.CollectionName),
            RetainedByRelease: false, Tags: []);
    }

    public static BuildDefinitionReference Definition(DefinitionState definition, BuildScope scope)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(scope);

        return new(definition.Id, definition.Name, DefinitionUrl(scope, definition.Id), DefinitionUri(definition.Id),
            DefinitionPath, DefinitionType, QueueStatus, DefinitionRevision, Project(scope), Queue(scope, definition.PoolId), Quality);
    }

    public static Timeline Timeline(BuildState build, BuildScope scope, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(scope);

        var records = BuildTimeline.Records(build, now).Select(Record).ToList();
        return new(build.PlanId, records.Max(record => record.LastModified), records,
            string.Create(CultureInfo.InvariantCulture, $"{scope.ProjectApis}/build/builds/{build.Id}/timeline/{build.PlanId}"));
    }

    public static string Status(BuildStatus status) => status switch
    {
        BuildStatus.NotStarted => "notStarted",
        BuildStatus.InProgress => "inProgress",
        _ => "completed",
    };

    /// <summary>The BuildResult of a completed build. An abandoned job fails its build: BuildResult has no abandoned value.</summary>
    public static string? ResultName(BuildState build)
    {
        ArgumentNullException.ThrowIfNull(build);
        return build.Outcome switch
        {
            null => null,
            JobOutcome.Succeeded => "succeeded",
            JobOutcome.SucceededWithIssues => "partiallySucceeded",
            JobOutcome.Canceled => "canceled",
            _ => "failed",
        };
    }

    private static TimelineRecord Record(TimelineEntry entry) => new(entry.Id, entry.ParentId, entry.Type, entry.Name,
        entry.Order, Camel(entry.State), entry.Result is { } result ? Camel(result) : null, entry.StartTime, entry.FinishTime,
        entry.LastModified, entry.WorkerName, entry.ErrorCount, entry.WarningCount, Attempt: 1, Issues(entry),
        entry.Task is { } task ? new TaskReference(task.Id, task.Name, task.Version) : null);

    private static List<Issue> Issues(TimelineEntry entry) => entry.Result switch
    {
        TimelineResult.Failed => [new Issue("error", $"{entry.Name} failed.")],
        TimelineResult.SucceededWithIssues => [new Issue("warning", $"{entry.Name} reported a warning.")],
        _ => [],
    };

    private static TeamProjectReference Project(BuildScope scope) =>
        AdoMapper.Project(scope.Project, scope.BaseUrl, scope.CollectionName);

    // The simulation has no separate queues: each server pool serves as its own queue, with the pool's id (F-081).
    private static AgentPoolQueue Queue(BuildScope scope, int poolId)
    {
        var pool = scope.Pools.First(candidate => candidate.Id == poolId);
        return new(pool.Id, pool.Name, new TaskAgentPoolReference(pool.Id, pool.Name, IsHosted: false));
    }

    private static string DefinitionUrl(BuildScope scope, int definitionId) =>
        string.Create(CultureInfo.InvariantCulture, $"{scope.ProjectApis}/build/definitions/{definitionId}");

    private static string DefinitionUri(int definitionId) =>
        string.Create(CultureInfo.InvariantCulture, $"vstfs:///Build/Definition/{definitionId}");

    /// <summary>Reason and commit for a build, from its own random sequence so they never change between reads.</summary>
    private static (string Reason, string SourceVersion) Details(BuildState build)
    {
        var random = BuildTimeline.RandomFor(build, DetailsSalt);
        var roll = random.NextDouble();
        var reason = roll < 0.7 ? "individualCI" : roll < 0.9 ? "manual" : "schedule";
        var version = string.Create(CultureInfo.InvariantCulture,
            $"{random.NextUInt64():x16}{random.NextUInt64():x16}{random.NextUInt64():x16}")[..40];
        return (reason, version);
    }

    private static string Camel<T>(T value) where T : struct, Enum => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
}
