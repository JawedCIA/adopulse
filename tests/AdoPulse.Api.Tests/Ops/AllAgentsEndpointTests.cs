using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Ops;

/// <summary>F-036 criterion 2: GET /api/ops/agents, every agent of the latest snapshot with its pool.</summary>
[Trait("Category", "Integration")]
public sealed class AllAgentsEndpointTests : IDisposable
{
    private static readonly DateTimeOffset _earlier = new(2026, 11, 17, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _latest = _earlier.AddSeconds(30);

    private readonly TestApi _api = new();

    public void Dispose() => _api.Dispose();

    private HttpClient Viewer() => _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

    private async Task<Guid> ProfileAsync(params string[] collections)
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, new
        {
            name = "Prod ADO",
            kind = "Server",
            baseUrl = "https://ado.example.local",
            collections = collections.Length == 0 ? ["DefaultCollection"] : collections,
            apiVersion = "7.0",
            authMode = "Pat",
            secret = "example-pat-for-tests-only",
        });
        return profile.Id;
    }

    private async Task SnapshotsAsync(params AgentSnapshot[] snapshots)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        db.AgentSnapshots.AddRange(snapshots);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static AgentSnapshot Agent(
        Guid profile, DateTimeOffset at, int agentId, int poolId = 1, string pool = "Linux", string version = "3.230.0",
        string status = "online") => new()
        {
            ProfileId = profile,
            PoolId = poolId,
            PoolName = pool,
            AgentId = agentId,
            AgentName = $"agent-{agentId:00}",
            Status = status,
            Enabled = true,
            Version = version,
            CapturedAt = at,
        };

    private async Task<JsonElement> GetAsync(string url)
    {
        using var client = Viewer();
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;
    }

    [Fact]
    public async Task Every_agent_of_the_latest_snapshot_comes_with_its_pool()
    {
        var profile = await ProfileAsync();
        await SnapshotsAsync(
            Agent(profile, _earlier, 9),
            Agent(profile, _latest, 2, status: "offline"),
            Agent(profile, _latest, 1),
            Agent(profile, _latest, 3, poolId: 2, pool: "Windows"),
            // The highest pool id with the name that sorts first: pools are ordered by name, not id.
            Agent(profile, _latest, 4, poolId: 9, pool: "Alpha"));

        var body = await GetAsync($"/api/ops/agents?connectionId={profile}");
        var agents = body.GetProperty("agents").EnumerateArray().ToList();

        Assert.Equal(
            [("Alpha", "agent-04"), ("Linux", "agent-01"), ("Linux", "agent-02"), ("Windows", "agent-03")],
            agents.Select(agent => (agent.GetProperty("poolName").GetString(), agent.GetProperty("name").GetString())));
        Assert.Equal(2, agents[3].GetProperty("poolId").GetInt32());
        Assert.All(agents, agent => Assert.False(agent.TryGetProperty("collection", out _)));
        Assert.Equal("offline", agents[2].GetProperty("status").GetString());
        Assert.Equal(_latest, agents[1].GetProperty("capturedAt").GetDateTimeOffset());
        var freshness = Assert.Single(body.GetProperty("freshness").EnumerateArray());
        Assert.Equal(_latest, freshness.GetProperty("asOf").GetDateTimeOffset());
    }

    [Fact]
    public async Task Each_agent_comes_with_its_os_family_and_description()
    {
        var profile = await ProfileAsync();
        AgentSnapshot With(AgentSnapshot agent, string? agentOs, string? description)
        {
            agent.AgentOs = agentOs;
            agent.OsDescription = description;
            return agent;
        }
        await SnapshotsAsync(
            With(Agent(profile, _latest, 1), "Windows_NT", "Microsoft Windows 10.0.20348"),
            With(Agent(profile, _latest, 2), "Linux", "Linux 6.8.0-1017-azure"),
            With(Agent(profile, _latest, 3), null, "Darwin 23.6.0"),
            With(Agent(profile, _latest, 4), null, null));

        var agents = (await GetAsync($"/api/ops/agents?connectionId={profile}")).GetProperty("agents").EnumerateArray().ToList();

        Assert.Equal(["windows", "linux", "macos", "other"], agents.Select(agent => agent.GetProperty("os").GetString()));
        Assert.Equal(
            ["Microsoft Windows 10.0.20348", "Linux 6.8.0-1017-azure", "Darwin 23.6.0", null],
            agents.Select(agent => agent.GetProperty("osDescription").GetString()));
        var poolAgents = (await GetAsync($"/api/ops/pools/1/agents?connectionId={profile}")).GetProperty("agents").EnumerateArray().ToList();
        Assert.Equal(["windows", "linux", "macos", "other"], poolAgents.Select(agent => agent.GetProperty("os").GetString()));
        Assert.Equal("Darwin 23.6.0", poolAgents[2].GetProperty("osDescription").GetString());
    }

    [Fact]
    public async Task Version_drift_is_judged_within_each_agents_own_pool()
    {
        var profile = await ProfileAsync();
        await SnapshotsAsync(
            Agent(profile, _latest, 1, version: "3.230.0"),
            Agent(profile, _latest, 2, version: "3.230.0"),
            Agent(profile, _latest, 3, version: "3.229.0"),
            // Windows runs an older version everywhere: that is its own baseline, not drift.
            Agent(profile, _latest, 4, poolId: 2, pool: "Windows", version: "3.225.0"),
            Agent(profile, _latest, 5, poolId: 2, pool: "Windows", version: "3.225.0"));

        var agents = (await GetAsync($"/api/ops/agents?connectionId={profile}")).GetProperty("agents").EnumerateArray().ToList();

        Assert.Equal(
            [null, null, "older", null, null],
            agents.Select(agent => agent.GetProperty("versionDrift").GetString()));
    }

    [Fact]
    public async Task With_two_collections_each_agent_is_listed_once_without_a_collection()
    {
        var profile = await ProfileAsync("DefaultCollection", "Archive");
        await SnapshotsAsync(
            Agent(profile, _latest, 1),
            Agent(profile, _latest, 2),
            Agent(profile, _latest, 3, poolId: 2, pool: "Windows"));

        var all = await GetAsync($"/api/ops/agents?connectionId={profile}");
        // A collection parameter is no longer a filter: it is ignored, and the same agents come back.
        var withCollection = await GetAsync($"/api/ops/agents?connectionId={profile}&collection=Archive");

        foreach (var body in new[] { all, withCollection })
        {
            var agents = body.GetProperty("agents").EnumerateArray().ToList();
            Assert.Equal(
                [("Linux", "agent-01"), ("Linux", "agent-02"), ("Windows", "agent-03")],
                agents.Select(agent => (agent.GetProperty("poolName").GetString(), agent.GetProperty("name").GetString())));
            Assert.All(agents, agent => Assert.False(agent.TryGetProperty("collection", out _)));
            var freshness = Assert.Single(body.GetProperty("freshness").EnumerateArray());
            Assert.Equal(JsonValueKind.Null, freshness.GetProperty("collection").ValueKind);
            Assert.Equal(_latest, freshness.GetProperty("asOf").GetDateTimeOffset());
        }
    }

    [Fact]
    public async Task With_no_data_yet_the_list_is_empty()
    {
        var profile = await ProfileAsync();

        var body = await GetAsync($"/api/ops/agents?connectionId={profile}");

        Assert.Empty(body.GetProperty("agents").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("freshness")[0].GetProperty("asOf").ValueKind);
    }

    [Fact]
    public async Task Bad_input_is_a_field_error_a_collection_is_ignored_and_an_unknown_connection_is_404()
    {
        var profile = await ProfileAsync();
        using var client = Viewer();

        using var missing = await client.GetAsync("/api/ops/agents", TestContext.Current.CancellationToken);
        using var unknownCollection = await client.GetAsync($"/api/ops/agents?connectionId={profile}&collection=Nope", TestContext.Current.CancellationToken);
        using var unknown = await client.GetAsync($"/api/ops/agents?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.True(JsonDocument.Parse(await TestApi.BodyAsync(missing)).RootElement.GetProperty("errors").TryGetProperty("connectionId", out _));
        Assert.Equal(HttpStatusCode.OK, unknownCollection.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Viewers_may_read_with_an_etag_and_anonymous_requests_are_refused()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();

        using var read = await viewer.GetAsync($"/api/ops/agents?connectionId={profile}", TestContext.Current.CancellationToken);
        using var refused = await anonymous.GetAsync($"/api/ops/agents?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
