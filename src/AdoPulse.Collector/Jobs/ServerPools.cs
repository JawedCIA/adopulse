using AdoPulse.AzureDevOps;
using AdoPulse.AzureDevOps.Dtos;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// Agent pools belong to the server, not a collection (F-081): Learn says "In Azure DevOps Server, agent pools are
/// scoped to the entire server". Which pools an account sees depends on its pool permissions, so the pools are listed
/// through every collection of the connection and merged by pool id; each pool's agents and job requests are then
/// read once, through a collection that listed it.
/// </summary>
public static class ServerPools
{
    /// <summary>A pool and the collections it was listed through, in the connection's order.</summary>
    public sealed record ServerPool(AgentPool Pool, IReadOnlyList<string> Collections);

    /// <summary>
    /// The connection's pools, merged by id, in the order first seen. If listing through any collection fails, this
    /// fails with a message naming it: a pool seen only through that collection would otherwise disappear.
    /// </summary>
    public static async Task<IReadOnlyList<ServerPool>> ListAsync(CollectorJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var pools = new Dictionary<int, (AgentPool Pool, List<string> Collections)>();
        var order = new List<int>();
        foreach (var collection in context.Profile.Collections)
        {
            IReadOnlyList<AgentPool> listed;
            try
            {
                listed = await context.Client.GetPoolsAsync(collection, cancellationToken);
            }
            catch (AdoException error)
            {
                throw new AdoException(error.Kind, $"Could not list agent pools through {collection}: {error.Message}", error.StatusCode, error.RetryAfter);
            }
            foreach (var pool in listed)
            {
                if (!pools.TryGetValue(pool.Id, out var entry))
                {
                    entry = (pool, []);
                    pools[pool.Id] = entry;
                    order.Add(pool.Id);
                }
                entry.Collections.Add(collection);
            }
        }
        return [.. order.Select(id => new ServerPool(pools[id].Pool, pools[id].Collections))];
    }

    /// <summary>Reads one pool's data through the first collection that listed it, trying the next when a read fails.</summary>
    public static async Task<T> ReadAsync<T>(ServerPool pool, Func<string, Task<T>> read)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(read);
        AdoException? last = null;
        foreach (var collection in pool.Collections)
        {
            try
            {
                return await read(collection);
            }
            catch (AdoException error)
            {
                last = error;
            }
        }
        throw last ?? new AdoException(AdoErrorKind.NotFound, $"No collection listed pool {pool.Pool.Id}.");
    }
}
