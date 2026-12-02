using System.Collections.Immutable;
using System.Globalization;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>Builds the initial world for a scenario. Draws from the random source in a fixed order.</summary>
internal static class WorldGenerator
{
    private const int MaxAgeMinutes = 365 * 24 * 60;

    private static readonly string[] _definitionKinds =
        ["CI", "Release", "Nightly", "PR validation", "Integration tests", "Security scan", "Docs", "Deploy"];

    public static SimulationState Generate(ScenarioDefinition scenario, DateTimeOffset start, SimulationRandom random)
    {
        // Draw order: every collection's projects, then the server's pools and agents, then every collection's
        // definitions. With one collection that is the order the mock drew in before pools moved to the server (F-081).
        var projectsByCollection = new List<ImmutableArray<ProjectState>>(scenario.Collections.Count);
        foreach (var collection in scenario.Collections)
        {
            var projects = ImmutableArray.CreateBuilder<ProjectState>(collection.Projects.Count);
            foreach (var project in collection.Projects)
            {
                projects.Add(new ProjectState(random.NextGuid(), project, Past(start, random), Revision: 1 + random.Next(500)));
            }
            projectsByCollection.Add(projects.MoveToImmutable());
        }

        var pools = GeneratePools(scenario.Pools, start, random);

        var nextDefinitionId = 1;
        var collections = ImmutableArray.CreateBuilder<CollectionState>(scenario.Collections.Count);
        for (var index = 0; index < scenario.Collections.Count; index++)
        {
            var collection = scenario.Collections[index];
            var projects = projectsByCollection[index];
            var definitions = ImmutableArray.CreateBuilder<DefinitionState>();
            foreach (var project in projects)
            {
                for (var number = 0; number < collection.DefinitionsPerProject; number++)
                {
                    // A collection's first definitions cover every server pool once, so no pool sits unused; the rest are weighted.
                    var ordinal = definitions.Count;
                    var poolId = ordinal < pools.Length ? pools[ordinal].Id : PickPool(pools, random);
                    definitions.Add(new DefinitionState(nextDefinitionId++, DefinitionName(project.Name, number), project.Id, poolId));
                }
            }

            collections.Add(new CollectionState(collection.Name, collection, projects, definitions.ToImmutable()));
        }

        var state = new SimulationState(scenario.Name, scenario.Seed, start, start, Step: 0,
            TimeSpan.FromSeconds(scenario.StepSeconds), collections.MoveToImmutable(), pools)
        {
            AgentOfflineChancePerHour = scenario.AgentOfflineChancePerHour,
            AgentDisableChancePerHour = scenario.AgentDisableChancePerHour,
        };

        // Work items draw from their own random stream (F-014), so seeding them shifts nothing above.
        return WorkItemSeeder.Seed(BuildHistoryGenerator.AddHistory(state));
    }

    /// <summary>The server's pools, with ids and agent ids unique across the server.</summary>
    private static ImmutableArray<PoolState> GeneratePools(IReadOnlyList<PoolScenario> scenarioPools, DateTimeOffset start, SimulationRandom random)
    {
        var nextPoolId = 1;
        var nextAgentId = 1;
        var pools = ImmutableArray.CreateBuilder<PoolState>(scenarioPools.Count);
        foreach (var pool in scenarioPools)
        {
            var poolId = nextPoolId++;
            var scope = random.NextGuid();
            var poolCreatedOn = Past(start, random);
            var agents = ImmutableArray.CreateBuilder<AgentState>(pool.Agents);
            for (var number = 1; number <= pool.Agents; number++)
            {
                var createdOn = Past(start, random);
                var version = pool.Versions[random.Next(pool.Versions.Count)];
                agents.Add(new AgentState(nextAgentId++, AgentName(pool.Name, number), version, pool.OsDescription,
                    Enabled: true, AgentStatus.Online, createdOn, StatusChangedOn: createdOn));
            }
            pools.Add(new PoolState(poolId, pool.Name, scope, poolCreatedOn, agents.MoveToImmutable(), []));
        }
        return pools.MoveToImmutable();
    }

    // Between one minute and a year before the start.
    private static DateTimeOffset Past(DateTimeOffset start, SimulationRandom random) =>
        start.AddMinutes(-(1 + random.Next(MaxAgeMinutes)));

    private static string AgentName(string pool, int number) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{pool.ToLowerInvariant().Replace(' ', '-')}-agent-{number:00}");

    private static string DefinitionName(string project, int index)
    {
        var kind = _definitionKinds[index % _definitionKinds.Length];
        var round = index / _definitionKinds.Length;
        return round == 0
            ? $"{project} {kind}"
            : string.Create(CultureInfo.InvariantCulture, $"{project} {kind} {round + 1}");
    }

    // Weighted by agent count, so each pool gets work in proportion to its capacity.
    private static int PickPool(ImmutableArray<PoolState> pools, SimulationRandom random)
    {
        var total = pools.Sum(pool => pool.Agents.Length);
        if (total == 0)
        {
            return pools[random.Next(pools.Length)].Id;
        }
        var ticket = random.Next(total);
        foreach (var pool in pools)
        {
            if (ticket < pool.Agents.Length)
            {
                return pool.Id;
            }
            ticket -= pool.Agents.Length;
        }
        return pools[^1].Id;
    }
}
