using AdoPulse.Api.Auth;
using AdoPulse.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Ops;

/// <summary>
/// Read endpoints for the Ops board (Viewer), for the connection chosen in the header selector. Queue,
/// runs, and failures arrive with F-031 to F-033 on the same pattern.
/// </summary>
public static class OpsEndpoints
{
    public static IEndpointRouteBuilder MapOpsEndpoints(this IEndpointRouteBuilder app)
    {
        var ops = app.MapGroup("/api/ops").RequireAuthorization(AppPolicies.Viewer).WithTags("Ops");

        ops.MapGet("/pools", async Task<Results<Ok<PoolsResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, AdoPulseDbContext db, OpsQueries queries, CancellationToken cancellationToken) =>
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
                return TypedResults.Ok(await queries.PoolsAsync(target.Profile!, target.Collections, cancellationToken));
            })
            .WithName("GetPools")
            .WithSummary("Agent counts per pool from the latest snapshot, with freshness per collection.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        ops.MapGet("/pools/{poolId:int}/agents", async Task<Results<Ok<AgentsResponse>, ValidationProblem, ProblemHttpResult>> (
                int poolId, string? connectionId, string? collection, AdoPulseDbContext db, OpsQueries queries, CancellationToken cancellationToken) =>
            {
                var target = await ResolveAsync(db, connectionId, collection, requireOne: true, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await queries.AgentsAsync(target.Profile!, target.Collections[0], poolId, cancellationToken));
            })
            .WithName("GetPoolAgents")
            .WithSummary("The agents of one pool from the latest snapshot.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    /// <summary>The profile and collections to read, or why not: a field error or a missing profile.</summary>
    private sealed record Target(ConnectionProfile? Profile, IReadOnlyList<string> Collections, ValidationProblem? Invalid, ProblemHttpResult? Missing);

    /// <summary>
    /// A missing or malformed connection id, or a collection the profile does not have, is a field
    /// error; an unknown profile is 404. With <paramref name="requireOne"/>, a profile with several
    /// collections needs one named.
    /// </summary>
    private static async Task<Target> ResolveAsync(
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

    private static Target Invalid(string field, string message) =>
        new(null, [], TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] }), null);
}
