using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using AdoPulse.MockAdo.Simulation;
using AdoPulse.MockAdo.Tests.Simulation;

namespace AdoPulse.MockAdo.Tests.Ado;

/// <summary>
/// F-081: on Azure DevOps Server, agent pools belong to the server, not a collection. Every collection's
/// distributedtask routes return the same pools, agents, and job requests, and every collection's builds run on them.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ServerPoolsTests : AdoApiTestBase
{
    private const string Default = "/DefaultCollection/_apis/distributedtask/pools";
    private const string Archive = "/Archive/_apis/distributedtask/pools";

    /// <summary>The test scenario with a second collection, Archive, both busy enough to queue.</summary>
    private static void AddArchive(JsonNode scenario, int buildsPerHour = 120)
    {
        var archive = scenario["collections"]![0]!.DeepClone();
        archive["name"] = "Archive";
        archive["projects"] = new JsonArray("Legacy", "Reporting");
        scenario["collections"]!.AsArray().Add(archive);
        foreach (var collection in scenario["collections"]!.AsArray())
        {
            collection!["buildsPerHour"] = buildsPerHour;
        }
    }

    private async Task<string> RawAsync(string url)
    {
        using var response = await GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Every_collection_returns_the_same_pools_agents_and_job_requests()
    {
        LoadScenario(scenario => AddArchive(scenario));
        Engine.Advance(TimeSpan.FromMinutes(45));

        var pools = await RawAsync(Default);
        Assert.Equal(pools, await RawAsync(Archive));
        Assert.Equal(["Windows", "Linux"], Values(JsonDocument.Parse(pools).RootElement).Select(pool => pool.GetProperty("name").GetString()));

        foreach (var pool in Engine.Current.Pools)
        {
            const string Detailed = "agents?includeAssignedRequest=true&includeLastCompletedRequest=true&includeCapabilities=true";
            var agents = await RawAsync($"{Default}/{pool.Id}/{Detailed}");
            var requests = await RawAsync($"{Default}/{pool.Id}/jobrequests");

            Assert.Equal(agents, await RawAsync($"{Archive}/{pool.Id}/{Detailed}"));
            Assert.Equal(requests, await RawAsync($"{Archive}/{pool.Id}/jobrequests"));
            Assert.Equal(pool.Agents.Select(agent => agent.Id),
                Values(JsonDocument.Parse(agents).RootElement).Select(agent => agent.GetProperty("id").GetInt32()));
            Assert.Equal(pool.Jobs.Select(job => job.RequestId),
                Values(JsonDocument.Parse(requests).RootElement).Select(request => request.GetProperty("requestId").GetInt64()));
        }
    }

    [Fact]
    public async Task Builds_of_two_collections_run_on_one_shared_pool()
    {
        LoadScenario(scenario =>
        {
            AddArchive(scenario, buildsPerHour: 300);
            scenario["pools"] = JsonNode.Parse("""[{ "name": "Shared", "agents": 2, "versions": ["3.248.0"] }]""");
        });
        Engine.Advance(TimeSpan.FromMinutes(40));
        var state = Engine.Current;
        var pool = Assert.Single(state.Pools);

        // Both collections' definitions are tied to the one server pool, and their jobs queue on it together.
        Assert.All(state.Collections.SelectMany(collection => collection.Definitions), definition => Assert.Equal(pool.Id, definition.PoolId));
        Assert.Equal(["Archive", "DefaultCollection"], pool.Jobs.Select(job => job.Collection).Distinct().Order(StringComparer.Ordinal));
        Assert.Contains(pool.Jobs, job => job.Collection == "Archive" && job.AgentId is not null);
        Assert.Contains(pool.Jobs, job => job.Collection == "DefaultCollection" && job.AgentId is not null);
        Assert.Contains(pool.Jobs, job => job.AssignTime is null);

        // First in, first out across collections: jobs start in the order they were queued, whichever collection they came from.
        var started = pool.Jobs.Where(job => job.AssignTime is not null).OrderBy(job => job.AssignTime).ThenBy(job => job.RequestId).ToList();
        Assert.Equal(started.OrderBy(job => job.QueueTime).ThenBy(job => job.RequestId).Select(job => job.RequestId), started.Select(job => job.RequestId));
        Assert.DoesNotContain(pool.Jobs, queued => queued.AssignTime is null
            && started.Any(job => job.AssignTime == state.Now && (job.QueueTime, job.RequestId).CompareTo((queued.QueueTime, queued.RequestId)) > 0));

        // Each job request's definition and owner are its own build, seen through its own collection only.
        var requests = Values(await GetJsonAsync($"{Default}/{pool.Id}/jobrequests"));
        foreach (var collection in state.Collections)
        {
            var other = state.Collections.Single(candidate => candidate.Name != collection.Name);
            var project = collection.Projects[0];
            var otherProject = other.Projects[0];
            var job = pool.Jobs.First(candidate => candidate.Collection == collection.Name && candidate.ProjectId == project.Id);
            var request = requests.Single(candidate => candidate.GetProperty("requestId").GetInt64() == job.RequestId);
            Assert.Equal(project.Id, request.GetProperty("scopeId").GetGuid());
            Assert.Equal(job.DefinitionId, request.GetProperty("definition").GetProperty("id").GetInt32());
            Assert.Equal(job.BuildId, request.GetProperty("owner").GetProperty("id").GetInt32());

            var build = await GetJsonAsync($"/{collection.Name}/{project.Name}/_apis/build/builds/{job.BuildId}");
            Assert.Equal(job.BuildNumber, build.GetProperty("buildNumber").GetString());
            Assert.Equal(pool.Id, build.GetProperty("queue").GetProperty("id").GetInt32());
            Assert.Equal(pool.Id, build.GetProperty("queue").GetProperty("pool").GetProperty("id").GetInt32());
            Assert.Equal("Shared", build.GetProperty("queue").GetProperty("pool").GetProperty("name").GetString());

            using var elsewhere = await GetAsync($"/{other.Name}/{otherProject.Name}/_apis/build/builds/{job.BuildId}");
            Assert.Equal(HttpStatusCode.NotFound, elsewhere.StatusCode);
            var otherBuilds = Values(await GetJsonAsync($"/{other.Name}/{otherProject.Name}/_apis/build/builds?$top=5000"));
            Assert.DoesNotContain(otherBuilds, candidate => candidate.GetProperty("id").GetInt32() == job.BuildId);
        }
    }

    [Fact]
    public void Each_collection_keeps_only_its_own_completed_builds()
    {
        LoadScenario(scenario => AddArchive(scenario, buildsPerHour: 200));
        Engine.Advance(TimeSpan.FromHours(2));
        var state = Engine.Current;

        foreach (var collection in state.Collections)
        {
            var projects = collection.Projects.Select(project => project.Id).ToHashSet();
            var builds = BuildCatalog.All(collection, state.Pools).ToList();
            Assert.NotEmpty(builds);
            Assert.All(builds, build => Assert.Contains(build.ProjectId, projects));
            Assert.All(builds, build => Assert.Contains(build.PoolId, state.Pools.Select(pool => pool.Id)));
        }
        var ids = state.Collections.SelectMany(collection => BuildCatalog.All(collection, state.Pools)).Select(build => build.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void Same_seed_gives_the_same_shared_pools_with_two_collections()
    {
        var json = TestScenarios.With(scenario => AddArchive(scenario));
        var first = new SimulationEngine(new ManualTimeProvider(), [new AgentJobStep(), new BuildStep()]);
        var second = new SimulationEngine(new ManualTimeProvider(), [new AgentJobStep(), new BuildStep()]);
        first.Load(ScenarioLoader.Parse(json));
        second.Load(ScenarioLoader.Parse(json));

        first.Advance(TimeSpan.FromHours(3));
        second.Advance(TimeSpan.FromHours(1));
        second.Advance(TimeSpan.FromHours(2));

        Assert.Equal(JsonSerializer.Serialize(first.Current), JsonSerializer.Serialize(second.Current));
    }
}
