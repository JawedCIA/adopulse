using AdoPulse.Api.Auth;
using AdoPulse.Api.Ops;
using AdoPulse.Api.Trends;
using AdoPulse.Data;
using Microsoft.AspNetCore.Http.HttpResults;

namespace AdoPulse.Api.Environments;

/// <summary>Deployments per environment (F-067), for Viewers.</summary>
public static class EnvironmentsEndpoints
{
    public static IEndpointRouteBuilder MapEnvironmentsEndpoints(this IEndpointRouteBuilder app)
    {
        var insights = app.MapGroup("/api/insights").RequireAuthorization(AppPolicies.Viewer).WithTags("Environments");

        insights.MapGet("/environments", async Task<Results<Ok<EnvironmentsResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, string? project, string? environment, string? window, string? kind, string? tier,
                AdoPulseDbContext db, EnvironmentsQueries queries, CancellationToken cancellationToken) =>
            {
                window ??= TrendsQueries.DefaultWindow;
                if (!TrendsQueries.Windows.ContainsKey(window))
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["window"] = [$"Choose a window: {string.Join(", ", TrendsQueries.Windows.Keys)}."] });
                }
                kind ??= "all";
                if (!EnvironmentsQueries.Kinds.Contains(kind))
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["kind"] = [$"Choose a kind: {string.Join(", ", EnvironmentsQueries.Kinds)}."] });
                }
                if (!string.IsNullOrEmpty(tier) && !EnvironmentTiers.All.Contains(tier))
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["tier"] = [$"Choose a tier: {string.Join(", ", EnvironmentTiers.All)}."] });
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
                return TypedResults.Ok(await queries.GetAsync(target.Profile!, target.Collections, window, project, environment, kind, cancellationToken, tier));
            })
            .WithName("GetEnvironments")
            .WithSummary("Deployments per environment (YAML pipelines deploying to Azure DevOps environments, and classic release pipeline stages): counts, success rate, last deployment, time between, per environment name across projects by week, and each project's stages in order.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
