using System.Collections.Immutable;
using System.Globalization;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// Adds each collection's <c>historicalBuilds</c> as completed builds before the simulation starts.
/// They arrive at the collection's buildsPerHour (or across 24 hours when that is 0), so history runs into
/// live builds at the same rate, and every one finishes before the start, so no agent is busy with history.
/// History draws from its own random sequence, derived from the seed, so it never shifts the main sequence.
/// Historical builds take the lowest build ids; they have no job request (pools start empty). They ran on the
/// server's pools, which every collection shares (F-081).
/// </summary>
internal static class BuildHistoryGenerator
{
    private const long SeedSalt = 0x0062_7569_6C64; // "build"
    private const int MaxWaitSeconds = 120;
    private static readonly TimeSpan _spanWithoutRate = TimeSpan.FromHours(24);

    public static SimulationState AddHistory(SimulationState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var random = new SimulationRandom(state.Seed ^ SeedSalt);
        var nextBuildId = state.NextBuildId;
        var pools = state.Pools.ToDictionary(pool => pool.Id);
        var collections = ImmutableArray.CreateBuilder<CollectionState>(state.Collections.Length);
        foreach (var collection in state.Collections)
        {
            collections.Add(WithHistory(collection, pools, state.StartTime, random, ref nextBuildId));
        }
        return state with { Collections = collections.MoveToImmutable(), NextBuildId = nextBuildId };
    }

    private static CollectionState WithHistory(
        CollectionState collection, Dictionary<int, PoolState> pools, DateTimeOffset start, SimulationRandom random, ref int nextBuildId)
    {
        var settings = collection.Settings;
        var definitions = collection.Definitions.Where(definition => pools[definition.PoolId].Agents.Length > 0).ToArray();
        var count = settings.HistoricalBuilds;
        if (count == 0 || definitions.Length == 0)
        {
            return collection;
        }

        var end = start - TimeSpan.FromMinutes(settings.JobMinutes[1]) - TimeSpan.FromSeconds(MaxWaitSeconds);
        var span = settings.BuildsPerHour > 0 ? TimeSpan.FromHours((double)count / settings.BuildsPerHour) : _spanWithoutRate;
        var spacing = span / count;
        var minSeconds = settings.JobMinutes[0] * 60;
        var maxSeconds = settings.JobMinutes[1] * 60;

        var builds = ImmutableSortedDictionary.CreateBuilder<int, BuildState>();
        for (var index = 0; index < count; index++)
        {
            var queueTime = end - span + spacing * (index + random.NextDouble());
            var definition = definitions[random.Next(definitions.Length)];
            var pool = pools[definition.PoolId];
            var agent = pool.Agents[random.Next(pool.Agents.Length)];
            var startTime = queueTime.AddSeconds(random.Next(MaxWaitSeconds + 1));
            var duration = TimeSpan.FromSeconds(minSeconds + random.Next(maxSeconds - minSeconds + 1));
            var outcome = AgentJobStep.PickOutcome(settings.Outcomes, random);
            var id = nextBuildId++;

            builds.Add(id, new BuildState(id,
                string.Create(CultureInfo.InvariantCulture, $"{queueTime:yyyyMMdd}.{id}"),
                definition.ProjectId, definition.Id, definition.Name, pool.Id, random.NextGuid(), random.NextGuid(),
                queueTime, duration, outcome, startTime, startTime + duration, outcome, agent.Name));
        }
        return collection with { CompletedBuilds = builds.ToImmutable() };
    }
}
