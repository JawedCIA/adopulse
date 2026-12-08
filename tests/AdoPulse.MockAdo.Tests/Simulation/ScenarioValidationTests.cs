using System.Text.Json.Nodes;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Simulation;

public sealed class ScenarioValidationTests
{
    [Theory]
    [InlineData("default")]
    [InlineData("large")]
    [InlineData("chaos")]
    [InlineData("multi")]
    public void Shipped_scenarios_load(string name)
    {
        Assert.True(ScenarioCatalog.TryLoad(name, out _));

        Assert.Equal(name, ScenarioCatalog.Load(name).Name);
    }

    [Fact]
    public void Catalog_lists_exactly_the_shipped_scenarios()
    {
        Assert.Equal(["chaos", "default", "large", "multi"], ScenarioCatalog.Names.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Large_scenario_has_200_agents_and_50000_historical_builds()
    {
        var large = ScenarioCatalog.Load("large");

        Assert.Equal(200, large.Pools.Sum(pool => pool.Agents));
        Assert.Equal(50_000, large.Collections.Sum(collection => collection.HistoricalBuilds));
    }

    [Fact]
    public void Multi_scenario_has_one_set_of_server_pools_for_both_collections()
    {
        var multi = ScenarioCatalog.Load("multi");

        // F-081: the Archive collection's former pools are two more server pools, named apart from the others.
        Assert.Equal(["DefaultCollection", "Archive"], multi.Collections.Select(collection => collection.Name));
        // F-098: Build lab runs an operating system that is none of the three, so the demo shows Other.
        Assert.Equal(["Windows", "Linux", "macOS", "Archive Windows", "Archive Linux", "Build lab"], multi.Pools.Select(pool => pool.Name));
        Assert.Equal([120, 60, 20, 16, 8, 4], multi.Pools.Select(pool => pool.Agents));
        Assert.Equal("FreeBSD 14.1-RELEASE", multi.Pools[^1].OsDescription);
    }

    [Theory]
    [InlineData("pools")]
    [InlineData("agentOfflineChancePerHour")]
    [InlineData("agentDisableChancePerHour")]
    public void Agent_settings_inside_a_collection_are_rejected_as_they_are_the_servers(string property)
    {
        // F-081: pools and agents belong to the server, so the old per-collection place is an unknown property.
        var json = TestScenarios.With(s => s["collections"]![0]![property] = property == "pools" ? s["pools"]!.DeepClone() : 0.1);

        var error = Assert.Throws<ScenarioValidationException>(() => ScenarioLoader.Parse(json));

        Assert.Contains(error.Errors, e => e.StartsWith($"collections[0].{property}", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("pools")]
    [InlineData("agentOfflineChancePerHour")]
    public void Server_pools_and_the_offline_rate_are_required(string property)
    {
        var json = TestScenarios.With(s => s.AsObject().Remove(property));

        var error = Assert.Throws<ScenarioValidationException>(() => ScenarioLoader.Parse(json));

        Assert.Contains(error.Errors, e => e.Contains(property, StringComparison.Ordinal));
    }

    [Fact]
    public void Server_agent_rates_must_be_between_0_and_1()
    {
        var json = TestScenarios.With(s =>
        {
            s["agentOfflineChancePerHour"] = 1.5;
            s["agentDisableChancePerHour"] = -0.1;
        });

        var error = Assert.Throws<ScenarioValidationException>(() => ScenarioLoader.Parse(json));

        Assert.Contains(error.Errors, e => e.StartsWith("agentOfflineChancePerHour", StringComparison.Ordinal));
        Assert.Contains(error.Errors, e => e.StartsWith("agentDisableChancePerHour", StringComparison.Ordinal));
    }

    [Fact]
    public void Chaos_scenario_turns_every_failure_on()
    {
        var chaos = ScenarioCatalog.Load("chaos");

        Assert.True(chaos.Chaos.ErrorRate > 0);
        Assert.True(chaos.Chaos.RateLimitRate > 0);
        Assert.True(chaos.Chaos.DropRate > 0);
        Assert.True(chaos.Chaos.LatencyMs[1] > 0);
    }

    [Fact]
    public void Default_scenario_has_failures_off()
    {
        var scenario = ScenarioCatalog.Load("default");

        Assert.Equal(0, scenario.Chaos.ErrorRate + scenario.Chaos.RateLimitRate + scenario.Chaos.DropRate);
    }

    [Theory]
    [InlineData("../appsettings")]
    [InlineData("default.json")]
    [InlineData("/etc/passwd")]
    [InlineData("Scenarios/default")]
    [InlineData("")]
    public void Catalog_never_resolves_paths_or_unknown_names(string name)
    {
        Assert.False(ScenarioCatalog.TryLoad(name, out _));
    }

    [Fact]
    public void Missing_field_is_reported_with_its_path()
    {
        var json = TestScenarios.With(s => s["pools"]![1]!.AsObject().Remove("agents"));

        var error = Assert.Throws<ScenarioValidationException>(() => ScenarioLoader.Parse(json));

        Assert.Contains(error.Errors, e => e.StartsWith("pools[1]", StringComparison.Ordinal) && e.Contains("agents", StringComparison.Ordinal));
    }

    [Fact]
    public void Negative_count_is_reported_with_its_path()
    {
        var json = TestScenarios.With(s => s["pools"]![1]!["agents"] = -1);

        var error = Assert.Throws<ScenarioValidationException>(() => ScenarioLoader.Parse(json));

        Assert.Contains(error.Errors, e => e.StartsWith("pools[1].agents", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("{\"name\":\"X\",\"state\":\"wellFormed\",\"hoursAgo\":1}", "state")]
    [InlineData("{\"name\":\"X\",\"state\":\"new\",\"hoursAgo\":-1}", "hoursAgo")]
    [InlineData("{\"name\":\"Platform\",\"state\":\"new\",\"hoursAgo\":1}", "name")]
    public void A_pending_project_needs_a_pending_state_a_time_and_a_name_of_its_own(string project, string field)
    {
        var json = TestScenarios.With(s => s["collections"]![0]!["pendingProjects"] = System.Text.Json.Nodes.JsonNode.Parse($"[{project}]"));

        var error = Assert.Throws<ScenarioValidationException>(() => ScenarioLoader.Parse(json));

        Assert.Contains(error.Errors, e => e.StartsWith($"collections[0].pendingProjects[0].{field}", StringComparison.Ordinal));
    }

    [Fact]
    public void Outcome_rates_must_sum_to_one()
    {
        var json = TestScenarios.With(s => s["collections"]![0]!["outcomes"]!["failed"] = 0.5);

        var error = Assert.Throws<ScenarioValidationException>(() => ScenarioLoader.Parse(json));

        Assert.Contains(error.Errors, e => e.StartsWith("collections[0].outcomes", StringComparison.Ordinal) && e.Contains("sum to 1", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("projects")]
    [InlineData("pools")]
    [InlineData("collections")]
    public void Duplicate_names_are_reported(string list)
    {
        var json = TestScenarios.With(s =>
        {
            var target = list switch
            {
                "collections" or "pools" => s[list]!.AsArray(),
                _ => s["collections"]![0]![list]!.AsArray(),
            };
            target.Add(target[0]!.DeepClone());
        });

        var error = Assert.Throws<ScenarioValidationException>(() => ScenarioLoader.Parse(json));

        Assert.Contains(error.Errors, e => e.Contains("duplicate", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Unknown_property_is_reported_with_its_path()
    {
        var json = TestScenarios.With(s => s["pools"]![0]!["agentz"] = 3);

        var error = Assert.Throws<ScenarioValidationException>(() => ScenarioLoader.Parse(json));

        Assert.Contains(error.Errors, e => e.Contains("pools[0]", StringComparison.Ordinal) && e.Contains("agentz", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("versions")]
    [InlineData("rates")]
    [InlineData("latency")]
    [InlineData("step")]
    public void Out_of_range_values_are_reported(string field)
    {
        var json = TestScenarios.With(s =>
        {
            switch (field)
            {
                case "versions": s["pools"]![0]!["versions"] = new JsonArray(); break;
                case "rates": s["chaos"]!["errorRate"] = 1.5; break;
                case "latency": s["chaos"]!["latencyMs"] = new JsonArray(50, 10); break;
                default: s["stepSeconds"] = 0; break;
            }
        });

        Assert.Throws<ScenarioValidationException>(() => ScenarioLoader.Parse(json));
    }

    [Fact]
    public void Every_problem_is_reported_at_once()
    {
        var json = TestScenarios.With(s =>
        {
            s["pools"]![0]!["agents"] = -1;
            s["collections"]![0]!["buildsPerHour"] = -5;
        });

        var error = Assert.Throws<ScenarioValidationException>(() => ScenarioLoader.Parse(json));

        Assert.True(error.Errors.Count >= 2);
        Assert.Contains("pools[0].agents", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Malformed_json_is_reported()
    {
        var error = Assert.Throws<ScenarioValidationException>(() => ScenarioLoader.Parse("{ not json"));

        Assert.NotEmpty(error.Errors);
    }
}
