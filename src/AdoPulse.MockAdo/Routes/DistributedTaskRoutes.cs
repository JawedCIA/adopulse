using System.Globalization;
using AdoPulse.MockAdo.Protocol;
using AdoPulse.MockAdo.Rest;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Routes;

/// <summary>
/// Agent pools, agents, and job requests (distributedtask area, api-version 7.0). On Azure DevOps Server, pools are
/// scoped to the whole server, so every collection's routes return the same pools, agents, and job requests (F-081);
/// the collection in the route only has to exist (the collection filter answers 404 otherwise).
/// </summary>
public static class DistributedTaskRoutes
{
    public static RouteGroupBuilder MapDistributedTaskRoutes(this RouteGroupBuilder collectionApis)
    {
        ArgumentNullException.ThrowIfNull(collectionApis);

        collectionApis.MapGet("/distributedtask/pools", (HttpRequest request, SimulationEngine engine) =>
        {
            var poolType = Query(request, "poolType");
            if (poolType is not null && !poolType.Equals("automation", StringComparison.OrdinalIgnoreCase)
                && !poolType.Equals("deployment", StringComparison.OrdinalIgnoreCase))
            {
                return AdoErrors.InvalidParameter($"The value '{poolType}' for poolType is not valid. Use automation or deployment.");
            }

            var poolName = Query(request, "poolName");
            // All simulated pools are automation pools; actionFilter and properties are accepted and ignored.
            var pools = poolType?.Equals("deployment", StringComparison.OrdinalIgnoreCase) == true
                ? []
                : engine.Current.Pools
                    .Where(pool => poolName is null || string.Equals(pool.Name, poolName, StringComparison.OrdinalIgnoreCase))
                    .Select(AdoMapper.Pool)
                    .ToList();
            return Results.Json(new ListEnvelope<TaskAgentPool>(pools.Count, pools));
        });

        collectionApis.MapGet("/distributedtask/pools/{poolId}/agents",
            (string poolId, HttpRequest request, SimulationEngine engine) =>
            {
                if (FindPool(engine, poolId) is not { } pool)
                {
                    return AdoErrors.PoolNotFound(poolId);
                }

                var agentName = Query(request, "agentName");
                var agents = pool.Agents
                    .Where(agent => agentName is null || string.Equals(agent.Name, agentName, StringComparison.OrdinalIgnoreCase))
                    .Select(agent => AdoMapper.Agent(pool, agent,
                        includeAssigned: Flag(request, "includeAssignedRequest"),
                        includeLastCompleted: Flag(request, "includeLastCompletedRequest"),
                        includeCapabilities: Flag(request, "includeCapabilities")))
                    .ToList();
                return Results.Json(new ListEnvelope<TaskAgent>(agents.Count, agents));
            });

        // Not documented on Microsoft Learn for 7.0 (open question); only api-version is supported.
        collectionApis.MapGet("/distributedtask/pools/{poolId}/jobrequests",
            (string poolId, SimulationEngine engine) =>
            {
                if (FindPool(engine, poolId) is not { } pool)
                {
                    return AdoErrors.PoolNotFound(poolId);
                }

                var requests = pool.Jobs.Select(job => AdoMapper.JobRequest(pool, job)).ToList();
                return Results.Json(new ListEnvelope<TaskAgentJobRequest>(requests.Count, requests));
            });

        return collectionApis;
    }

    internal static CollectionState Collection(SimulationEngine engine, string name) =>
        engine.Current.Collections.First(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));

    private static PoolState? FindPool(SimulationEngine engine, string poolId) =>
        int.TryParse(poolId, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? engine.Current.Pools.FirstOrDefault(pool => pool.Id == id)
            : null;

    private static string? Query(HttpRequest request, string name) =>
        request.Query.TryGetValue(name, out var values) && values.Count > 0 ? values[0] : null;

    // Only "true" (any case) turns an option on, like a boolean query parameter.
    private static bool Flag(HttpRequest request, string name) =>
        string.Equals(Query(request, name), "true", StringComparison.OrdinalIgnoreCase);
}
