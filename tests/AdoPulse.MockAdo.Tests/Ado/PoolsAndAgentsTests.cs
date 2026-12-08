using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Ado;

[Trait("Category", "Integration")]
public sealed class PoolsAndAgentsTests : AdoApiTestBase
{
    private const string Pools = $"{Collection}/distributedtask/pools";

    [Fact]
    public async Task Pools_list_the_scenario_pools_with_their_size()
    {
        var pools = Values(await GetJsonAsync(Pools));

        Assert.Equal(["Windows", "Linux"], pools.Select(p => p.GetProperty("name").GetString()));
        Assert.Equal([12, 6], pools.Select(p => p.GetProperty("size").GetInt32()));
        Assert.Equal(Pool("Windows").Id, pools[0].GetProperty("id").GetInt32());
        Assert.Equal("automation", pools[0].GetProperty("poolType").GetString());
        Assert.False(pools[0].GetProperty("isHosted").GetBoolean());
    }

    [Theory]
    [InlineData("poolName=Linux", new[] { "Linux" })]
    [InlineData("poolName=linux", new[] { "Linux" })]
    [InlineData("poolName=Nope", new string[0])]
    [InlineData("poolType=automation", new[] { "Windows", "Linux" })]
    [InlineData("poolType=deployment", new string[0])]
    public async Task Pools_honor_pool_name_and_type(string query, string[] expected)
    {
        var pools = Values(await GetJsonAsync($"{Pools}?{query}"));

        Assert.Equal(expected, pools.Select(p => p.GetProperty("name").GetString()));
    }

    [Fact]
    public async Task Invalid_pool_type_returns_ado_400()
    {
        using var response = await GetAsync($"{Pools}?poolType=floating");

        await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Agents_list_the_pool_agents()
    {
        var pool = Pool("Linux");

        var agents = Values(await GetJsonAsync($"{Pools}/{pool.Id}/agents"));

        Assert.Equal(pool.Agents.Select(a => a.Name), agents.Select(a => a.GetProperty("name").GetString()));
        var first = agents[0];
        Assert.Equal("online", first.GetProperty("status").GetString());
        Assert.True(first.GetProperty("enabled").GetBoolean());
        Assert.Equal(pool.Agents[0].Version, first.GetProperty("version").GetString());
        Assert.Equal(pool.Agents[0].OsDescription, first.GetProperty("osDescription").GetString());
    }

    [Fact]
    public async Task Requests_appear_only_when_asked_for()
    {
        LoadScenario(s => s["collections"]![0]!["buildsPerHour"] = 600);
        Engine.Advance(TimeSpan.FromMinutes(30));
        var pool = Engine.Current.Pools[0];

        var plain = Values(await GetJsonAsync($"{Pools}/{pool.Id}/agents"));
        var detailed = Values(await GetJsonAsync($"{Pools}/{pool.Id}/agents?includeAssignedRequest=true&includeLastCompletedRequest=true"));

        Assert.All(plain, agent =>
        {
            Assert.False(agent.TryGetProperty("assignedRequest", out _));
            Assert.False(agent.TryGetProperty("lastCompletedRequest", out _));
        });
        var busy = pool.Agents.First(agent => agent.AssignedRequestId is not null);
        var busyJson = detailed.Single(agent => agent.GetProperty("id").GetInt32() == busy.Id);
        Assert.Equal(busy.AssignedRequestId, busyJson.GetProperty("assignedRequest").GetProperty("requestId").GetInt64());
        Assert.Contains(detailed, agent => agent.TryGetProperty("lastCompletedRequest", out _));
    }

    [Fact]
    public async Task Agent_name_filters_and_capabilities_are_optional()
    {
        var pool = Pool("Windows");
        var name = pool.Agents[2].Name;

        var filtered = Values(await GetJsonAsync($"{Pools}/{pool.Id}/agents?agentName={name}"));
        var withCapabilities = Values(await GetJsonAsync($"{Pools}/{pool.Id}/agents?agentName={name}&includeCapabilities=true"));

        Assert.Equal([name], filtered.Select(a => a.GetProperty("name").GetString()));
        Assert.False(filtered[0].TryGetProperty("systemCapabilities", out _));
        Assert.Equal(name, withCapabilities[0].GetProperty("systemCapabilities").GetProperty("Agent.Name").GetString());
    }

    [Theory]
    [InlineData("Microsoft Windows 10.0.20348", "Windows_NT")]
    [InlineData("Linux 6.8.0-1017-azure", "Linux")]
    [InlineData("Darwin 23.6.0", "Darwin")]
    [InlineData("FreeBSD 14.1-RELEASE", null)]
    public async Task Agents_report_their_os_description_and_agent_os_only_for_the_three_known_families(string description, string? agentOs)
    {
        LoadScenario(s => s["pools"]![1]!["osDescription"] = description);
        var pool = Engine.Current.Pools[1];

        var agents = Values(await GetJsonAsync($"{Pools}/{pool.Id}/agents?includeCapabilities=true"));

        Assert.All(agents, agent =>
        {
            Assert.Equal(description, agent.GetProperty("osDescription").GetString());
            var capabilities = agent.GetProperty("systemCapabilities");
            Assert.Equal(agentOs, capabilities.TryGetProperty("Agent.OS", out var value) ? value.GetString() : null);
        });
    }

    [Fact]
    public async Task Job_requests_show_queued_running_and_finished_jobs()
    {
        LoadScenario(s =>
        {
            s["collections"]![0]!["buildsPerHour"] = 600;
            s["pools"] = JsonNode.Parse("""[{ "name": "Solo", "agents": 1, "versions": ["3.248.0"] }]""");
        });
        Engine.Advance(TimeSpan.FromMinutes(40));
        var pool = Pool("Solo");

        var requests = Values(await GetJsonAsync($"{Pools}/{pool.Id}/jobrequests"));

        Assert.Equal(pool.Jobs.Length, requests.Length);
        Assert.All(requests, request => Assert.Equal(pool.Id, request.GetProperty("poolId").GetInt32()));
        Assert.Contains(requests, IsQueued);
        Assert.Contains(requests, request => request.TryGetProperty("assignTime", out _) && !request.TryGetProperty("finishTime", out _));
        Assert.Contains(requests, request => request.TryGetProperty("result", out _));
        var running = requests.Single(request => request.TryGetProperty("assignTime", out _) && !request.TryGetProperty("finishTime", out _));
        Assert.Equal(pool.Agents[0].Name, running.GetProperty("reservedAgent").GetProperty("name").GetString());
    }

    private static bool IsQueued(JsonElement request) =>
        !request.TryGetProperty("assignTime", out _) && request.TryGetProperty("queueTime", out _);

    [Theory]
    [InlineData("999/agents")]
    [InlineData("abc/agents")]
    [InlineData("999/jobrequests")]
    [InlineData("-1/jobrequests")]
    public async Task Unknown_or_non_numeric_pool_returns_ado_404(string route)
    {
        using var response = await GetAsync($"{Pools}/{route}");

        var body = await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("PlaceholderPoolNotFound", body.GetProperty("typeKey").GetString());
    }

    [Fact]
    public async Task Agent_state_changes_show_through_the_api()
    {
        LoadScenario(s => s["agentOfflineChancePerHour"] = 1);
        Engine.Advance(TimeSpan.FromHours(2));
        var offline = Engine.Current.Pools.SelectMany(p => p.Agents.Select(a => (Pool: p, Agent: a)))
            .First(pair => pair.Agent.Status == AgentStatus.Offline);

        var agents = Values(await GetJsonAsync($"{Pools}/{offline.Pool.Id}/agents"));

        var json = agents.Single(agent => agent.GetProperty("id").GetInt32() == offline.Agent.Id);
        Assert.Equal("offline", json.GetProperty("status").GetString());
        Assert.Equal(offline.Agent.StatusChangedOn, json.GetProperty("statusChangedOn").GetDateTimeOffset());
    }
}
