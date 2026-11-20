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

        insights.MapGet("/pull-requests", async Task<Results<Ok<PullRequestsResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, string? project, string? repository, string? window,
                AdoPulseDbContext db, PullRequestQueries queries, CancellationToken cancellationToken) =>
            {
                window ??= PullRequestQueries.DefaultWindow;
                if (!PullRequestQueries.Windows.ContainsKey(window))
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["window"] = [$"Choose a window: {string.Join(", ", PullRequestQueries.Windows.Keys)}."],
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
                return TypedResults.Ok(await queries.PullRequestsAsync(target.Profile!, target.Collections, window, project, repository, cancellationToken));
            })
            .WithName("GetPullRequests")
            .WithSummary("Pull request health: open ones by age with what needs attention (drafts apart), those closed in the last 7 (the default) or 30 days with time to complete, each repository, the oldest open ones with links, and the filter choices.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        insights.MapGet("/attachments", async Task<Results<Ok<AttachmentsResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, string? project, string? testCases, string? mismatches, string? window,
                AdoPulseDbContext db, AttachmentQueries queries, CancellationToken cancellationToken) =>
            {
                var errors = new Dictionary<string, string[]>();
                window ??= AttachmentQueries.DefaultWindow;
                if (!AttachmentQueries.Windows.ContainsKey(window))
                {
                    errors["window"] = [$"Choose a window: {string.Join(", ", AttachmentQueries.Windows.Keys)}."];
                }
                var testCasesOnly = false;
                if (testCases is not null && !bool.TryParse(testCases, out testCasesOnly))
                {
                    errors["testCases"] = ["Use true or false."];
                }
                var mismatchesOnly = false;
                if (mismatches is not null && !bool.TryParse(mismatches, out mismatchesOnly))
                {
                    errors["mismatches"] = ["Use true or false."];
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
                return TypedResults.Ok(await queries.AttachmentsAsync(target.Profile!, target.Collections, window, project, testCasesOnly, mismatchesOnly, cancellationToken));
            })
            .WithName("GetAttachments")
            .WithSummary("Files attached to work items in the last 7 (the default) or 30 days: totals, per type (test cases marked), per day, and the most recently attached work items with links.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
