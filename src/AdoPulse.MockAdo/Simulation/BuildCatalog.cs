using System.Diagnostics.CodeAnalysis;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// Reads a collection's builds: completed ones from <see cref="CollectionState.CompletedBuilds"/>, queued and
/// running ones from the pools' jobs (a job that has not finished is a build that has not completed).
/// </summary>
public static class BuildCatalog
{
    /// <summary>Every build of the collection: completed ones by id, then queued and running ones.</summary>
    public static IEnumerable<BuildState> All(CollectionState collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        return collection.CompletedBuilds.Values.Concat(Active(collection));
    }

    public static bool TryFind(CollectionState collection, int buildId, [NotNullWhen(true)] out BuildState? build)
    {
        ArgumentNullException.ThrowIfNull(collection);
        if (collection.CompletedBuilds.TryGetValue(buildId, out build))
        {
            return true;
        }
        build = Active(collection).FirstOrDefault(candidate => candidate.Id == buildId);
        return build is not null;
    }

    private static IEnumerable<BuildState> Active(CollectionState collection) =>
        collection.Pools.SelectMany(pool => pool.Jobs
            .Where(job => job.FinishTime is null)
            .Select(job => BuildState.FromJob(job, pool)));
}
