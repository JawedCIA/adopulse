using AdoPulse.Api.Audit;
using AdoPulse.Api.Auth;
using AdoPulse.Api.Ops;
using AdoPulse.Api.Security;
using AdoPulse.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Trends;

/// <summary>Trends and DORA metrics (F-060): reads for Viewers, the deployment pipeline set for Admins.</summary>
public static class TrendsEndpoints
{
    public static IEndpointRouteBuilder MapTrendsEndpoints(this IEndpointRouteBuilder app)
    {
        var insights = app.MapGroup("/api/insights").RequireAuthorization(AppPolicies.Viewer).WithTags("Trends");

        insights.MapGet("/dora", async Task<Results<Ok<DoraResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, string? project, string? window,
                AdoPulseDbContext db, TrendsQueries queries, CancellationToken cancellationToken) =>
            {
                window ??= TrendsQueries.DefaultWindow;
                if (!TrendsQueries.Windows.ContainsKey(window))
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["window"] = [$"Choose a window: {string.Join(", ", TrendsQueries.Windows.Keys)}."] });
                }
                var target = await OpsEndpoints.ResolveAsync(db, connectionId, collection, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.DoraAsync(target.Profile!, target.Collections, window, project, cancellationToken));
            })
            .WithName("GetDora")
            .WithSummary("DORA metrics over runs of the pipelines marked as deployments: deployments per week, change failure rate, time to restore, and pull request cycle time, with the previous window.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        insights.MapGet("/trends", async Task<Results<Ok<TrendsResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, string? project, string? weeks,
                AdoPulseDbContext db, TrendsQueries queries, CancellationToken cancellationToken) =>
            {
                var count = TrendsQueries.DefaultWeeks;
                if (weeks is not null && (!int.TryParse(weeks, out count) || count < TrendsQueries.MinWeeks || count > TrendsQueries.MaxWeeks))
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["weeks"] = [$"Choose from {TrendsQueries.MinWeeks} to {TrendsQueries.MaxWeeks} weeks."],
                    });
                }
                var target = await OpsEndpoints.ResolveAsync(db, connectionId, collection, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.TrendsAsync(target.Profile!, target.Collections, count, project, cancellationToken));
            })
            .WithName("GetTrends")
            .WithSummary("Weekly trends (UTC weeks from Monday): pipeline runs, deployments, test pass rate, and pull requests.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        var admin = app.MapGroup("/api/admin/trends").RequireAuthorization(AppPolicies.Admin).WithTags("Trends");

        admin.MapGet("/deployment-pipelines", async Task<Results<Ok<DeploymentPipelinesResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, AdoPulseDbContext db, CancellationToken cancellationToken) =>
            {
                var target = await OpsEndpoints.ResolveAsync(db, connectionId, null, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await ListAsync(db, target.Profile!, cancellationToken));
            })
            .WithName("GetDeploymentPipelines")
            .WithSummary("Admin only: every pipeline seen in collected builds, whether it is marked as a deployment, and the version to send back with a change.");

        admin.MapPut("/deployment-pipelines", async Task<Results<Ok<DeploymentPipelinesResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, DeploymentPipelinesRequest request, HttpContext context, AdoPulseDbContext db, AuditWriter audit,
                TimeProvider time, CancellationToken cancellationToken) =>
            {
                var target = await OpsEndpoints.ResolveAsync(db, connectionId, null, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                var profile = target.Profile!;
                var current = await ListAsync(db, profile, cancellationToken);
                if (!string.Equals(request.Version, current.Version, StringComparison.OrdinalIgnoreCase))
                {
                    return TypedResults.Problem(title: "Changed by someone else",
                        detail: "The deployment pipelines were changed after you loaded them. Reload and try again.", statusCode: StatusCodes.Status409Conflict);
                }
                var known = current.Pipelines.ToDictionary(
                    pipeline => (pipeline.Collection.ToUpperInvariant(), pipeline.Project.ToUpperInvariant(), pipeline.DefinitionId));
                var chosen = new List<DeploymentPipelineItem>();
                foreach (var pipeline in request.Pipelines ?? [])
                {
                    if (!known.TryGetValue(((pipeline.Collection ?? "").ToUpperInvariant(), (pipeline.Project ?? "").ToUpperInvariant(), pipeline.DefinitionId), out var item))
                    {
                        return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                        {
                            ["pipelines"] = ["Mark only pipelines from the list: one of them has no collected builds in this connection."],
                        });
                    }
                    chosen.Add(item);
                }
                chosen = [.. chosen.DistinctBy(item => (item.Collection, item.Project, item.DefinitionId))];

                await db.DeploymentPipelines.Where(pipeline => pipeline.ProfileId == profile.Id).ExecuteDeleteAsync(cancellationToken);
                db.DeploymentPipelines.AddRange(chosen.Select(item => new DeploymentPipeline
                {
                    ProfileId = profile.Id,
                    Collection = item.Collection,
                    Project = item.Project,
                    DefinitionId = item.DefinitionId,
                    DefinitionName = item.Name.Length <= 256 ? item.Name : item.Name[..256],
                }));
                var actor = context.User.Identity?.Name ?? "unknown";
                var set = await db.DeploymentPipelineSets.SingleOrDefaultAsync(candidate => candidate.ProfileId == profile.Id, cancellationToken);
                if (set is null)
                {
                    set = new DeploymentPipelineSet { ProfileId = profile.Id, UpdatedBy = actor };
                    db.DeploymentPipelineSets.Add(set);
                }
                set.Version = Guid.NewGuid();
                set.UpdatedAt = time.GetUtcNow();
                set.UpdatedBy = actor.Length <= 256 ? actor : actor[..256];
                audit.Add(actor, context.Connection.RemoteIpAddress?.ToString(), "deploymentPipelines.update", "connection", profile.Id.ToString(),
                    chosen.Count == 0 ? "none" : string.Join(", ", chosen.Select(item => $"{item.Project}/{item.Name}")));
                await db.SaveChangesAsync(cancellationToken);
                return TypedResults.Ok(await ListAsync(db, profile, cancellationToken));
            })
            .RequireAntiforgeryHeader()
            .WithName("PutDeploymentPipelines")
            .WithSummary("Admin only: replaces the set of pipelines marked as deployments; refused with 409 when it changed since it was loaded.")
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<DeploymentPipelinesResponse> ListAsync(AdoPulseDbContext db, ConnectionProfile profile, CancellationToken cancellationToken)
    {
        var seen = await db.CompletedBuilds.AsNoTracking()
            .Where(run => run.ProfileId == profile.Id)
            .GroupBy(run => new { run.Collection, run.ProjectName, run.DefinitionId })
            .Select(group => new { group.Key.Collection, group.Key.ProjectName, group.Key.DefinitionId, LastRun = group.Max(run => run.FinishTime) })
            .ToListAsync(cancellationToken);
        var names = await db.CompletedBuilds.AsNoTracking()
            .Where(run => run.ProfileId == profile.Id)
            .Select(run => new { run.Collection, run.DefinitionId, run.DefinitionName, run.FinishTime })
            .ToListAsync(cancellationToken);
        var marked = await db.DeploymentPipelines.AsNoTracking().Where(pipeline => pipeline.ProfileId == profile.Id).ToListAsync(cancellationToken);
        var set = await db.DeploymentPipelineSets.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.ProfileId == profile.Id, cancellationToken);

        var items = seen.Select(pipeline => new DeploymentPipelineItem(
                pipeline.Collection, pipeline.ProjectName, pipeline.DefinitionId,
                names.Where(run => run.Collection == pipeline.Collection && run.DefinitionId == pipeline.DefinitionId).MaxBy(run => run.FinishTime)?.DefinitionName ?? "",
                marked.Any(mark => mark.Collection == pipeline.Collection && mark.DefinitionId == pipeline.DefinitionId
                    && string.Equals(mark.Project, pipeline.ProjectName, StringComparison.OrdinalIgnoreCase)),
                pipeline.LastRun))
            .ToList();
        // A marked pipeline with no runs left (retention) stays listed, so it can be unmarked.
        items.AddRange(marked
            .Where(mark => !items.Any(item => item.Collection == mark.Collection && item.DefinitionId == mark.DefinitionId))
            .Select(mark => new DeploymentPipelineItem(mark.Collection, mark.Project, mark.DefinitionId, mark.DefinitionName, true, null)));
        return new DeploymentPipelinesResponse(profile.Id, (set?.Version ?? Guid.Empty).ToString(),
            [.. items.OrderBy(item => item.Collection, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Project, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)]);
    }
}
