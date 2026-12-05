using System.Globalization;
using AdoPulse.Api.Auth;
using AdoPulse.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Ops;

/// <summary>
/// Read endpoints for the Ops board (Viewer), for the connection chosen in the header selector: pools and
/// agents (F-030, F-036) and the queue (F-031). Runs and failures arrive with F-032 and F-033 on the same pattern.
/// </summary>
public static class OpsEndpoints
{
    public static IEndpointRouteBuilder MapOpsEndpoints(this IEndpointRouteBuilder app)
    {
        var ops = app.MapGroup("/api/ops").RequireAuthorization(AppPolicies.Viewer).WithTags("Ops");

        ops.MapGet("/overview", async Task<Results<Ok<OverviewResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, AdoPulseDbContext db, OverviewQueries queries, CancellationToken cancellationToken) =>
            {
                var target = await ResolveAsync(db, connectionId, collection, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.GetAsync(target.Profile!, target.Collections, cancellationToken));
            })
            .WithName("GetOverview")
            .WithSummary("The Overview: queue, agents, running pipelines, and results with their times; health checks; and the System layer figures.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        ops.MapGet("/overview/inventory", async Task<Results<Ok<InventoryResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, AdoPulseDbContext db, InventoryQueries queries, CancellationToken cancellationToken) =>
            {
                var target = await ResolveAsync(db, connectionId, null, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.GetAsync(target.Profile!, cancellationToken));
            })
            .WithName("GetInventory")
            .WithSummary("The platform inventory for the Overview (F-076): the whole server's figures, each with its status and as-of time, and the counts per collection.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        ops.MapGet("/overview/timeline", async Task<Results<Ok<TimelineResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, int? minutes, AdoPulseDbContext db, TimelineQueries queries, CancellationToken cancellationToken) =>
            {
                var window = minutes ?? TimelineQueries.DefaultMinutes;
                if (window is < TimelineQueries.MinMinutes or > TimelineQueries.MaxMinutes)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["minutes"] = [$"Choose from {TimelineQueries.MinMinutes} to {TimelineQueries.MaxMinutes} minutes."],
                    });
                }
                var target = await ResolveAsync(db, connectionId, collection, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.GetAsync(target.Profile!, target.Collections, window, cancellationToken));
            })
            .WithName("GetOverviewTimeline")
            .WithSummary("The Overview timeline: per minute, queued jobs, agents busy, idle, and offline, pipelines running, runs succeeded and failed, and the p95 wait; minutes without a capture are gaps.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        // Pools belong to the server, not a collection (F-081): the pool endpoints take no collection.
        ops.MapGet("/pools", async Task<Results<Ok<PoolsResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, AdoPulseDbContext db, OpsQueries queries, CancellationToken cancellationToken) =>
            {
                var target = await ResolveAsync(db, connectionId, null, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.PoolsAsync(target.Profile!, cancellationToken));
            })
            .WithName("GetPools")
            .WithSummary("Agent counts per pool from the latest snapshot, each pool once per connection, with its freshness.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        ops.MapGet("/pools/{poolId:int}/agents", async Task<Results<Ok<AgentsResponse>, ValidationProblem, ProblemHttpResult>> (
                int poolId, string? connectionId, AdoPulseDbContext db, OpsQueries queries, CancellationToken cancellationToken) =>
            {
                var target = await ResolveAsync(db, connectionId, null, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.AgentsAsync(target.Profile!, poolId, cancellationToken));
            })
            .WithName("GetPoolAgents")
            .WithSummary("The agents of one pool from the latest snapshot.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        ops.MapGet("/agents", async Task<Results<Ok<AllAgentsResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, AdoPulseDbContext db, OpsQueries queries, CancellationToken cancellationToken) =>
            {
                var target = await ResolveAsync(db, connectionId, null, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.AllAgentsAsync(target.Profile!, cancellationToken));
            })
            .WithName("GetAllAgents")
            .WithSummary("Every agent of the latest snapshot with its pool, sorted by pool and agent name, each once per connection.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        ops.MapGet("/agents/timeline", async Task<Results<Ok<AgentTimelineResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? range, string? poolId,
                AdoPulseDbContext db, AgentHistoryQueries queries, CancellationToken cancellationToken) =>
            {
                var history = await ResolveHistoryAsync(db, connectionId, range, poolId, cancellationToken);
                if (history.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (history.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.TimelineAsync(history.Profile!, history.Range!, history.PoolId, cancellationToken));
            })
            .WithName("GetAgentsTimeline")
            .WithSummary("Busy, idle, offline, and disabled agents per time slice, averaged over the slice's snapshots, for one pool or all: 1h, 24h (the default), or 7d.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        ops.MapGet("/agents/load", async Task<Results<Ok<AgentLoadResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? range, string? poolId,
                AdoPulseDbContext db, AgentHistoryQueries queries, CancellationToken cancellationToken) =>
            {
                var history = await ResolveHistoryAsync(db, connectionId, range, poolId, cancellationToken);
                if (history.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (history.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.LoadAsync(history.Profile!, history.Range!, history.PoolId, cancellationToken));
            })
            .WithName("GetAgentsLoad")
            .WithSummary("Per agent over the range, most jobs first: jobs taken and busy share, with the jobs recorded without an agent.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        ops.MapGet("/runs/running", async Task<Results<Ok<RunningPipelinesResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, string? project,
                AdoPulseDbContext db, PipelineQueries queries, CancellationToken cancellationToken) =>
            {
                var target = await ResolveAsync(db, connectionId, collection, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.RunningAsync(target.Profile!, target.Collections, project, cancellationToken));
            })
            .WithName("GetRunningPipelines")
            .WithSummary("Pipeline runs in progress at the latest capture, longest running first, with stages, typical duration, stuck flag, and a link to each run.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        ops.MapGet("/runs/failed", async Task<Results<Ok<FailedRunsResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, string? project, string? definition, string? window, string? top, string? cursor,
                AdoPulseDbContext db, FailureQueries queries, CancellationToken cancellationToken) =>
            {
                var errors = new Dictionary<string, string[]>();
                window ??= FailureQueries.DefaultWindow;
                if (!FailureQueries.Windows.ContainsKey(window))
                {
                    errors["window"] = [$"Choose a window: {string.Join(", ", FailureQueries.Windows.Keys)}."];
                }
                var count = FailureQueries.DefaultTop;
                if (top is not null && (!int.TryParse(top, NumberStyles.None, CultureInfo.InvariantCulture, out count) || count is < 1 or > FailureQueries.MaxTop))
                {
                    errors["top"] = [$"Ask for 1 to {FailureQueries.MaxTop} runs."];
                }
                int? definitionId = null;
                if (definition is not null)
                {
                    if (int.TryParse(definition, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
                    {
                        definitionId = parsed;
                    }
                    else
                    {
                        errors["definition"] = ["A pipeline is chosen by its numeric id."];
                    }
                }
                FailureQueries.Cursor? after = null;
                if (cursor is not null && (after = FailureQueries.Cursor.Decode(cursor)) is null)
                {
                    errors["cursor"] = ["Use the nextCursor of an earlier response."];
                }
                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }
                var target = await ResolveAsync(db, connectionId, collection, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.FailedAsync(target.Profile!, target.Collections, window, project, definitionId, count, after, cancellationToken));
            })
            .WithName("GetFailedRuns")
            .WithSummary("Failed pipeline runs in the last 24 hours (the default) or 7 days, newest first and paged, with where each failed, a summary with the failure rate and the most failing pipelines and tasks, and the filter choices.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        ops.MapGet("/deployments/active", async Task<Results<Ok<ActiveDeploymentsResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, AdoPulseDbContext db, ActiveDeploymentQueries queries, CancellationToken cancellationToken) =>
            {
                var target = await ResolveAsync(db, connectionId, collection, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.ActiveAsync(target.Profile!, target.Collections, cancellationToken));
            })
            .WithName("GetActiveDeployments")
            .WithSummary("Deployments in progress and waiting (F-088) at each project's last read: in progress longest running first, then waiting longest waiting first, with the counts and how many projects were read.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        ops.MapGet("/wall/today", async Task<Results<Ok<WallTodayResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, string? since, AdoPulseDbContext db, WallQueries queries, TimeProvider time,
                CancellationToken cancellationToken) =>
            {
                var target = await ResolveAsync(db, connectionId, collection, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                var now = time.GetUtcNow();
                if (!DateTimeOffset.TryParse(since, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var start)
                    || start > now || start < now - WallQueries.LongestDay)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["since"] = ["Send since as the viewer's local midnight: a date and time with its offset, at most 24 hours ago and not in the future."],
                    });
                }
                return TypedResults.Ok(await queries.TodayAsync(target.Profile!, target.Collections, start, cancellationToken));
            })
            .WithName("GetWallToday")
            .WithSummary("The wall's figures since the viewer's local midnight and for the last hour (F-086): people active (counts only, each person once) and production deployments finished.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        ops.MapGet("/tasks", async Task<Results<Ok<TasksResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, AdoPulseDbContext db, TaskUsageQueries queries, CancellationToken cancellationToken) =>
            {
                var target = await ResolveAsync(db, connectionId, collection, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.TasksAsync(target.Profile!, target.Collections, cancellationToken));
            })
            .WithName("GetTasks")
            .WithSummary("Every task the pipelines use (F-085), from each pipeline's latest run read: how many pipelines use it, each major version in use, and when it was last seen; with the pipelines read and the retention window.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        ops.MapGet("/tasks/usage", async Task<Results<Ok<TaskUsageResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, string? taskId, string? definitionId, string? top, string? cursor,
                AdoPulseDbContext db, TaskUsageQueries queries, CancellationToken cancellationToken) =>
            {
                var errors = new Dictionary<string, string[]>();
                Guid? task = null;
                if (taskId is not null)
                {
                    if (Guid.TryParse(taskId, out var parsedTask))
                    {
                        task = parsedTask;
                    }
                    else
                    {
                        errors["taskId"] = ["A task is chosen by its id (a GUID)."];
                    }
                }
                int? definition = null;
                if (definitionId is not null)
                {
                    if (int.TryParse(definitionId, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedDefinition))
                    {
                        definition = parsedDefinition;
                    }
                    else
                    {
                        errors["definitionId"] = ["A pipeline is chosen by its numeric id."];
                    }
                }
                var count = TaskUsageQueries.DefaultTop;
                if (top is not null && (!int.TryParse(top, NumberStyles.None, CultureInfo.InvariantCulture, out count) || count is < 1 or > TaskUsageQueries.MaxTop))
                {
                    errors["top"] = [$"Ask for 1 to {TaskUsageQueries.MaxTop} rows."];
                }
                TaskUsageQueries.Cursor? after = null;
                if (cursor is not null && (after = TaskUsageQueries.Cursor.Decode(cursor)) is null)
                {
                    errors["cursor"] = ["Use the nextCursor of an earlier response."];
                }
                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }
                var target = await ResolveAsync(db, connectionId, collection, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.UsageAsync(target.Profile!, target.Collections, task, definition, count, after, cancellationToken));
            })
            .WithName("GetTaskUsage")
            .WithSummary("One row per pipeline and task version (F-085), for one task (by pipeline name) or one pipeline (by task name), paged with top and the cursor, with a link to the run read.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        ops.MapGet("/queue", async Task<Results<Ok<QueueResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, AdoPulseDbContext db, OpsQueries queries, CancellationToken cancellationToken) =>
            {
                var target = await ResolveAsync(db, connectionId, null, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.QueueAsync(target.Profile!, cancellationToken));
            })
            .WithName("GetQueue")
            .WithSummary("Jobs queued and running per pool from the latest queue snapshot, each pool once per connection.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        ops.MapGet("/queue/waits", async Task<Results<Ok<WaitsResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? range, int? poolId,
                AdoPulseDbContext db, OpsQueries queries, CancellationToken cancellationToken) =>
            {
                if (!WaitSlices.TryGetRange(range ?? WaitSlices.DefaultRange, out var spec))
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["range"] = [$"Choose a range: {string.Join(", ", WaitSlices.RangeNames)}."],
                    });
                }
                var target = await ResolveAsync(db, connectionId, null, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.WaitsAsync(target.Profile!, spec, poolId, cancellationToken));
            })
            .WithName("GetQueueWaits")
            .WithSummary("Job wait times (p50 and p95) per time slice over a range: 1h, 6h, 24h (the default), or 7d.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    /// <summary>The profile and collections to read, or why not: a field error or a missing profile.</summary>
    internal sealed record Target(ConnectionProfile? Profile, IReadOnlyList<string> Collections, ValidationProblem? Invalid, ProblemHttpResult? Missing);

    /// <summary>
    /// A missing or malformed connection id, or a collection the profile does not have, is a field
    /// error; an unknown profile is 404. With <paramref name="requireOne"/>, a profile with several
    /// collections needs one named.
    /// </summary>
    internal static async Task<Target> ResolveAsync(
        AdoPulseDbContext db, string? connectionId, string? collection, bool requireOne, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(connectionId, out var id))
        {
            return Invalid("connectionId", "Choose a connection: send its id as connectionId.");
        }
        var profile = await db.ConnectionProfiles.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (profile is null)
        {
            return new Target(null, [], null, TypedResults.Problem(title: "Connection not found", statusCode: StatusCodes.Status404NotFound));
        }

        if (!string.IsNullOrEmpty(collection))
        {
            var match = profile.Collections.FirstOrDefault(candidate => string.Equals(candidate, collection, StringComparison.OrdinalIgnoreCase));
            return match is null
                ? Invalid("collection", $"This connection has no collection named '{collection}'.")
                : new Target(profile, [match], null, null);
        }
        if (requireOne && profile.Collections.Count != 1)
        {
            return Invalid("collection", "This connection has several collections: name one as collection.");
        }
        return new Target(profile, profile.Collections, null, null);
    }

    /// <summary>The profile, range, and optional pool of an agents history request (F-084), or why not.</summary>
    internal sealed record History(ConnectionProfile? Profile, WaitSlices.RangeSpec? Range, int? PoolId, ValidationProblem? Invalid, ProblemHttpResult? Missing);

    /// <summary>An unknown range or a pool id that is not a positive number is a field error; then the connection as for every Ops endpoint.</summary>
    private static async Task<History> ResolveHistoryAsync(
        AdoPulseDbContext db, string? connectionId, string? range, string? poolId, CancellationToken cancellationToken)
    {
        if (!AgentHistoryQueries.TryGetRange(range, out var spec))
        {
            return new History(null, null, null, TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["range"] = [$"Choose a range: {string.Join(", ", AgentHistoryQueries.RangeNames)}."],
            }), null);
        }
        int? pool = null;
        if (poolId is not null)
        {
            if (!int.TryParse(poolId, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed) || parsed < 1)
            {
                return new History(null, null, null, TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["poolId"] = ["Send a pool's id, a positive number, as poolId."],
                }), null);
            }
            pool = parsed;
        }
        var target = await ResolveAsync(db, connectionId, null, requireOne: false, cancellationToken);
        return new History(target.Profile, spec, pool, target.Invalid, target.Missing);
    }

    private static Target Invalid(string field, string message) =>
        new(null, [], TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] }), null);
}
