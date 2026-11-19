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

        insights.MapGet("/tests", async Task<Results<Ok<TestsResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, string? project, string? definition, string? window,
                AdoPulseDbContext db, TestQueries queries, CancellationToken cancellationToken) =>
            {
                var errors = new Dictionary<string, string[]>();
                window ??= TestQueries.DefaultWindow;
                if (!TestQueries.Windows.ContainsKey(window))
                {
                    errors["window"] = [$"Choose a window: {string.Join(", ", TestQueries.Windows.Keys)}."];
                }
                int? definitionId = null;
                if (definition is not null)
                {
                    if (int.TryParse(definition, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                    {
                        definitionId = parsed;
                    }
                    else
                    {
                        errors["definition"] = ["A pipeline is chosen by its numeric id."];
                    }
                }
                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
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
                return TypedResults.Ok(await queries.TestsAsync(target.Profile!, target.Collections, window, project, definitionId, cancellationToken));
            })
            .WithName("GetTests")
            .WithSummary("Test pass rate over 7 (the default) or 30 days: overall, per pipeline worst first, and per day; flaky tests where Analytics is available; and the filter choices.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
