using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Ops;

/// <summary>Criterion 1: the Ops read endpoints for pools and agents, from the latest snapshot.</summary>
[Trait("Category", "Integration")]
public sealed class OpsEndpointTests : IDisposable
{
    private static readonly DateTimeOffset _earlier = new(2026, 11, 16, 9, 0, 0, TimeSpan.Zero);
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
        Guid profile, DateTimeOffset at, int agentId, string status, bool enabled = true, bool busy = false,
        int poolId = 1, string pool = "Linux", string collection = "DefaultCollection") => new()
        {
            ProfileId = profile,
            Collection = collection,
            PoolId = poolId,
            PoolName = pool,
            AgentId = agentId,
            AgentName = $"agent-{agentId:00}",
            Status = status,
            Enabled = enabled,
            Busy = busy,
            Version = "3.230.0",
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
    public async Task Pools_are_summarized_from_the_latest_snapshot_only()
    {
        var profile = await ProfileAsync();
        await SnapshotsAsync(
            Agent(profile, _earlier, 1, "offline"),
            Agent(profile, _earlier, 2, "offline"),
            Agent(profile, _latest, 1, "online", busy: true),
            Agent(profile, _latest, 2, "online"),
            Agent(profile, _latest, 3, "online", enabled: false),
            Agent(profile, _latest, 4, "offline"),
            Agent(profile, _latest, 5, "online", poolId: 2, pool: "Windows"));

        var result = await GetAsync($"/api/ops/pools?connectionId={profile}");
        var pools = result.GetProperty("pools").EnumerateArray().ToList();
        var linux = pools.Single(pool => pool.GetProperty("poolName").GetString() == "Linux");

        Assert.Equal(["Linux", "Windows"], pools.Select(pool => pool.GetProperty("poolName").GetString()));
        Assert.Equal(4, linux.GetProperty("total").GetInt32());
        Assert.Equal(3, linux.GetProperty("online").GetInt32());
        Assert.Equal(1, linux.GetProperty("offline").GetInt32());
        Assert.Equal(1, linux.GetProperty("busy").GetInt32());
        Assert.Equal(1, linux.GetProperty("idle").GetInt32());
        Assert.Equal(1, linux.GetProperty("disabled").GetInt32());
        Assert.Equal("DefaultCollection", linux.GetProperty("collection").GetString());
        var freshness = Assert.Single(result.GetProperty("freshness").EnumerateArray());
        Assert.Equal(_latest, freshness.GetProperty("asOf").GetDateTimeOffset());
        Assert.Equal("never", freshness.GetProperty("collectorState").GetString());
    }

    [Fact]
    public async Task The_collection_filter_limits_pools_to_one_collection()
    {
        var profile = await ProfileAsync("DefaultCollection", "Second");
        await SnapshotsAsync(
            Agent(profile, _latest, 1, "online"),
            Agent(profile, _latest, 2, "online", collection: "Second", pool: "Second pool"));

        var all = await GetAsync($"/api/ops/pools?connectionId={profile}");
        var second = await GetAsync($"/api/ops/pools?connectionId={profile}&collection=Second");

        Assert.Equal(2, all.GetProperty("pools").GetArrayLength());
        Assert.Equal(2, all.GetProperty("freshness").GetArrayLength());
        Assert.Equal("Second pool", Assert.Single(second.GetProperty("pools").EnumerateArray()).GetProperty("poolName").GetString());
    }

    [Fact]
    public async Task A_pools_agents_come_from_the_latest_snapshot_sorted_by_name()
    {
        var profile = await ProfileAsync();
        await SnapshotsAsync(
            Agent(profile, _earlier, 9, "online"),
            Agent(profile, _latest, 2, "offline"),
            Agent(profile, _latest, 1, "online", busy: true),
            Agent(profile, _latest, 3, "online", poolId: 2, pool: "Windows"));

        var result = await GetAsync($"/api/ops/pools/1/agents?connectionId={profile}");
        var agents = result.GetProperty("agents").EnumerateArray().ToList();

        Assert.Equal(["agent-01", "agent-02"], agents.Select(agent => agent.GetProperty("name").GetString()));
        Assert.True(agents[0].GetProperty("busy").GetBoolean());
        Assert.Equal("online", agents[0].GetProperty("status").GetString());
        Assert.True(agents[0].GetProperty("enabled").GetBoolean());
        Assert.Equal("3.230.0", agents[0].GetProperty("version").GetString());
        Assert.Equal(1, agents[0].GetProperty("id").GetInt32());
        Assert.Equal(_latest, result.GetProperty("asOf").GetDateTimeOffset());
    }

    [Fact]
    public async Task With_no_data_yet_the_lists_are_empty_and_there_is_no_snapshot_time()
    {
        var profile = await ProfileAsync();

        var pools = await GetAsync($"/api/ops/pools?connectionId={profile}");
        var agents = await GetAsync($"/api/ops/pools/1/agents?connectionId={profile}");

        Assert.Empty(pools.GetProperty("pools").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, Assert.Single(pools.GetProperty("freshness").EnumerateArray()).GetProperty("asOf").ValueKind);
        Assert.Empty(agents.GetProperty("agents").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, agents.GetProperty("asOf").ValueKind);
    }

    [Fact]
    public async Task An_unknown_connection_is_404()
    {
        using var client = Viewer();

        using var pools = await client.GetAsync($"/api/ops/pools?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);
        using var agents = await client.GetAsync($"/api/ops/pools/1/agents?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, pools.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, agents.StatusCode);
    }

    [Theory]
    [InlineData("/api/ops/pools", "connectionId")]
    [InlineData("/api/ops/pools?connectionId=not-a-guid", "connectionId")]
    [InlineData("/api/ops/pools/1/agents", "connectionId")]
    public async Task A_missing_or_malformed_connection_is_a_field_error(string url, string field)
    {
        using var client = Viewer();

        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        var errors = JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement.GetProperty("errors");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(errors.TryGetProperty(field, out _));
    }

    [Fact]
    public async Task A_collection_the_connection_does_not_have_is_a_field_error()
    {
        var profile = await ProfileAsync();
        using var client = Viewer();

        using var response = await client.GetAsync($"/api/ops/pools?connectionId={profile}&collection=Other", TestContext.Current.CancellationToken);
        var errors = JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement.GetProperty("errors");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(errors.TryGetProperty("collection", out _));
    }

    [Fact]
    public async Task With_several_collections_the_agents_endpoint_needs_one()
    {
        var profile = await ProfileAsync("DefaultCollection", "Second");
        using var client = Viewer();

        using var response = await client.GetAsync($"/api/ops/pools/1/agents?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement.GetProperty("errors").TryGetProperty("collection", out _));
    }

    [Fact]
    public async Task Viewers_may_read_and_anonymous_requests_are_refused()
    {
        var profile = await ProfileAsync();
        using var anonymous = _api.Factory.CreateClient();
        using var signedOut = await anonymous.GetAsync($"/api/ops/pools?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);
        Assert.Equal(JsonValueKind.Object, (await GetAsync($"/api/ops/pools?connectionId={profile}")).ValueKind);
    }
}
