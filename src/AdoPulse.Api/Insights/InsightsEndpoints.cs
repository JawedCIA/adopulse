using AdoPulse.Api.Auth;
using AdoPulse.Api.Ops;
using AdoPulse.Data;
using Microsoft.AspNetCore.Http.HttpResults;

namespace AdoPulse.Api.Insights;

/// <summary>Read endpoints for the Insights areas (Viewer): work items (F-040), later tests and pull requests.</summary>
public static class InsightsEndpoints
{
    public static IEndpointRouteBuilder MapInsightsEndpoints(this IEndpointRouteBuilder app)
    {
        var insights = app.MapGroup("/api/insights").RequireAuthorization(AppPolicies.Viewer).WithTags("Insights");

        insights.MapGet("/work-items", async Task<Results<Ok<WorkItemsResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, string? project,
                AdoPulseDbContext db, WorkItemQueries queries, CancellationToken cancellationToken) =>
            {
                var target = await OpsEndpoints.ResolveAsync(db, connectionId, collection, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.CountsAsync(target.Profile!, target.Collections, project, cancellationToken));
            })
            .WithName("GetWorkItemCounts")
            .WithSummary("Work item counts by project, type, and state with state categories, totals, and how far counting has got.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
