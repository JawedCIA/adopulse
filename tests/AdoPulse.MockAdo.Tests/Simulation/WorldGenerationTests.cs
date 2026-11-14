using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Simulation;

public sealed class WorldGenerationTests
{
    private static SimulationState Generate(ScenarioDefinition? scenario = null)
    {
        var engine = new SimulationEngine(new ManualTimeProvider(), []);
        engine.Load(scenario ?? TestScenarios.Valid());
        return engine.Current;
    }

    [Fact]
    public void Builds_collections_projects_pools_and_agents_from_the_scenario()
    {
        var world = Generate();

        var collection = Assert.Single(world.Collections);
        Assert.Equal("DefaultCollection", collection.Name);
        Assert.Equal(["Platform", "Payments"], collection.Projects.Select(project => project.Name));
        Assert.Equal(["Windows", "Linux"], collection.Pools.Select(pool => pool.Name));
        Assert.Equal([4, 2], collection.Pools.Select(pool => pool.Agents.Length));
    }

    [Fact]
    public void Agents_have_names_versions_and_creation_times()
    {
        var world = Generate();
        var windows = world.Collections[0].Pools[0];

        Assert.Equal(["windows-agent-01", "windows-agent-02", "windows-agent-03", "windows-agent-04"], windows.Agents.Select(agent => agent.Name));
        Assert.All(windows.Agents, agent =>
        {
            Assert.Contains(agent.Version, (string[])["3.248.0", "3.246.0"]);
            Assert.True(agent.CreatedOn < world.Now);
            Assert.True(agent.Enabled);
            Assert.Equal(AgentStatus.Online, agent.Status);
        });
    }

    [Fact]
    public void Ids_are_unique_across_the_world()
    {
        var world = Generate();
        var pools = world.Collections.SelectMany(collection => collection.Pools).ToList();
        var agents = pools.SelectMany(pool => pool.Agents).ToList();
        var projects = world.Collections.SelectMany(collection => collection.Projects).ToList();

        Assert.Equal(pools.Count, pools.Select(pool => pool.Id).Distinct().Count());
        Assert.Equal(agents.Count, agents.Select(agent => agent.Id).Distinct().Count());
        Assert.Equal(projects.Count, projects.Select(project => project.Id).Distinct().Count());
        Assert.DoesNotContain(Guid.Empty, projects.Select(project => project.Id));
    }

    [Fact]
    public void World_starts_at_the_clock_time_with_the_scenario_identity()
    {
        var world = Generate();

        Assert.Equal("test", world.ScenarioName);
        Assert.Equal(42, world.Seed);
        Assert.Equal(ManualTimeProvider.DefaultStart, world.StartTime);
        Assert.Equal(world.StartTime, world.Now);
        Assert.Equal(TimeSpan.FromSeconds(5), world.StepDuration);
    }

    [Fact]
    public void Large_scenario_generates_200_agents()
    {
        var large = ScenarioCatalog.Load("large");

        var world = Generate(large);

        Assert.Equal(200, world.Collections.Sum(collection => collection.Pools.Sum(pool => pool.Agents.Length)));
    }
}
