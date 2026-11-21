using AdoPulse.Api.Auth;
using AdoPulse.Api.Ops;
using AdoPulse.Data;
using Microsoft.AspNetCore.Http.HttpResults;

namespace AdoPulse.Api.Usage;

/// <summary>Who was active (F-050): counts for Viewers, names for Admins only.</summary>
public static class UsageEndpoints
{
    public static IEndpointRouteBuilder MapUsageEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGroup("/api/usage").RequireAuthorization(AppPolicies.Viewer).WithTags("Usage")
            .MapGet("/", async Task<Results<Ok<UsageResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, string? project, string? window,
                AdoPulseDbContext db, UsageQueries queries, CancellationToken cancellationToken) =>
            {
                window ??= UsageQueries.DefaultWindow;
                if (!UsageQueries.Windows.ContainsKey(window))
                {
                    return WindowError();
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
                return TypedResults.Ok(await queries.UsageAsync(target.Profile!, target.Collections, window, project, cancellationToken));
            })
            .WithName("GetUsage")
            .WithSummary("How many people were active (changed work items, requested builds, opened pull requests, pushed code): in the last 24 hours, 7 days, and 30 days, per day, per kind, and the busiest hour. Counts only.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        app.MapGroup("/api/admin/usage").RequireAuthorization(AppPolicies.Admin).WithTags("Usage")
            .MapGet("/people", async Task<Results<Ok<UsagePeopleResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, string? project, string? window,
                AdoPulseDbContext db, UsageQueries queries, CancellationToken cancellationToken) =>
            {
                window ??= UsageQueries.DefaultWindow;
                if (!UsageQueries.Windows.ContainsKey(window))
                {
                    return WindowError();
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
                return TypedResults.Ok(await queries.PeopleAsync(target.Profile!, target.Collections, window, project, cancellationToken));
            })
            .WithName("GetUsagePeople")
            .WithSummary("Admin only: each person active in the window, busiest first, with actions per kind and when last active, and the link to the server's own activity log.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static ValidationProblem WindowError() => TypedResults.ValidationProblem(new Dictionary<string, string[]>
    {
        ["window"] = [$"Choose a window: {string.Join(", ", UsageQueries.Windows.Keys)}."],
    });
}
