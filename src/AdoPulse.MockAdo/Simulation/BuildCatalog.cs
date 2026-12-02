using System.Diagnostics.CodeAnalysis;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// Reads a collection's builds: completed ones from <see cref="CollectionState.CompletedBuilds"/>, queued and
/// running ones from the server pools' jobs that came from this collection (a job that has not finished is a build
/// that has not completed). The pools are shared by every collection (F-081), so jobs are matched by collection.
/// </summary>
public static class BuildCatalog
{
    /// <summary>Every build of the collection: completed ones by id, then queued and running ones.</summary>
    public static IEnumerable<BuildState> All(CollectionState collection, IEnumerable<PoolState> pools)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(pools);
        return collection.CompletedBuilds.Values.Concat(Active(collection, pools));
    }

    public static bool TryFind(CollectionState collection, IEnumerable<PoolState> pools, int buildId, [NotNullWhen(true)] out BuildState? build)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(pools);
        if (collection.CompletedBuilds.TryGetValue(buildId, out build))
        {
            return true;
        }
        build = Active(collection, pools).FirstOrDefault(candidate => candidate.Id == buildId);
        return build is not null;
    }

    private static IEnumerable<BuildState> Active(CollectionState collection, IEnumerable<PoolState> pools) =>
        pools.SelectMany(pool => pool.Jobs
            .Where(job => job.FinishTime is null && string.Equals(job.Collection, collection.Name, StringComparison.Ordinal))
            .Select(job => BuildState.FromJob(job, pool)));
}
