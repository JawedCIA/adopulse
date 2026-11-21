using AdoPulse.Api.Auth;
using AdoPulse.Api.Ops;
using AdoPulse.Data;
using Microsoft.AspNetCore.Http.HttpResults;

namespace AdoPulse.Api.Platform;

/// <summary>Platform health (F-051), for Viewers.</summary>
public static class PlatformEndpoints
{
    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder app)
    {
        var platform = app.MapGroup("/api/platform").RequireAuthorization(AppPolicies.Viewer).WithTags("Platform");

        platform.MapGet("/health", async Task<Results<Ok<PlatformHealthResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, string? window,
                AdoPulseDbContext db, PlatformQueries queries, CancellationToken cancellationToken) =>
            {
                window ??= PlatformQueries.DefaultWindow;
                if (!PlatformQueries.Windows.ContainsKey(window))
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["window"] = [$"Choose a window: {string.Join(", ", PlatformQueries.Windows.Keys)}."],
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
                return TypedResults.Ok(await queries.HealthAsync(target.Profile!, target.Collections, window, cancellationToken));
            })
            .WithName("GetPlatformHealth")
            .WithSummary("How the Azure DevOps server answers AdoPulse: an up, degraded, or down status with reasons, availability, response times and errors per API area, a timeline, and projects stuck being created or deleted.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
