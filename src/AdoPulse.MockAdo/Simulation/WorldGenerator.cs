using System.Collections.Immutable;
using System.Globalization;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>Builds the initial world for a scenario. Draws from the random source in a fixed order.</summary>
internal static class WorldGenerator
{
    private const int MaxAgeMinutes = 365 * 24 * 60;

    public static SimulationState Generate(ScenarioDefinition scenario, DateTimeOffset start, SimulationRandom random)
    {
        var nextPoolId = 1;
        var nextAgentId = 1;
        var collections = ImmutableArray.CreateBuilder<CollectionState>(scenario.Collections.Count);

        foreach (var collection in scenario.Collections)
        {
            var projects = ImmutableArray.CreateBuilder<ProjectState>(collection.Projects.Count);
            foreach (var project in collection.Projects)
            {
                projects.Add(new ProjectState(random.NextGuid(), project, Past(start, random)));
            }

            var pools = ImmutableArray.CreateBuilder<PoolState>(collection.Pools.Count);
            foreach (var pool in collection.Pools)
            {
                var agents = ImmutableArray.CreateBuilder<AgentState>(pool.Agents);
                for (var number = 1; number <= pool.Agents; number++)
                {
                    var createdOn = Past(start, random);
                    var version = pool.Versions[random.Next(pool.Versions.Count)];
                    agents.Add(new AgentState(nextAgentId++, AgentName(pool.Name, number), version, Enabled: true,
                        AgentStatus.Online, createdOn, StatusChangedOn: createdOn));
                }
                pools.Add(new PoolState(nextPoolId++, pool.Name, agents.MoveToImmutable()));
            }

            collections.Add(new CollectionState(collection.Name, projects.MoveToImmutable(), pools.MoveToImmutable()));
        }

        return new SimulationState(scenario.Name, scenario.Seed, start, start, Step: 0,
            TimeSpan.FromSeconds(scenario.StepSeconds), collections.MoveToImmutable());
    }

    // Between one minute and a year before the start.
    private static DateTimeOffset Past(DateTimeOffset start, SimulationRandom random) =>
        start.AddMinutes(-(1 + random.Next(MaxAgeMinutes)));

    private static string AgentName(string pool, int number) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{pool.ToLowerInvariant().Replace(' ', '-')}-agent-{number:00}");
}
