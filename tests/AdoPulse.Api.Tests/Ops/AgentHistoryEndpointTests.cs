using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Ops;

/// <summary>F-084 criteria 2, 4, and 5: GET /api/ops/agents/timeline and GET /api/ops/agents/load.</summary>
[Trait("Category", "Integration")]
public sealed class AgentHistoryEndpointTests : IDisposable
{
    // 09:07:30, so the 1h window is 08:10 to 09:10 in 12 slices of 5 minutes; the last slice starts at 09:05.
    private static readonly DateTimeOffset _now = new(2026, 11, 17, 9, 7, 30, TimeSpan.Zero);

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));

    public void Dispose() => _api.Dispose();

    private HttpClient Viewer() => _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

    private static int _nextProfile;

    private async Task<Guid> ProfileAsync(params string[] collections)
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, new
        {
            name = $"Prod ADO {Interlocked.Increment(ref _nextProfile)}",
            kind = "Server",
            baseUrl = "https://ado.example.local",
            collections = collections.Length == 0 ? ["DefaultCollection"] : collections,
            apiVersion = "7.0",
            authMode = "Pat",
            secret = "example-pat-for-tests-only",
        });
        return profile.Id;
    }

    private async Task StoreAsync(IEnumerable<AgentSnapshot>? agents = null, IEnumerable<JobWait>? waits = null)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        var snapshots = (agents ?? []).ToList();
        db.AgentSnapshots.AddRange(snapshots);
        // The agents job sums each capture into the agent's hour as it stores the snapshot (F-084); so does this.
        db.AgentHours.AddRange(snapshots
            .GroupBy(snapshot => (snapshot.ProfileId, snapshot.PoolId, snapshot.AgentId, Hour: AgentHour.HourOf(snapshot.CapturedAt)))
            .Select(group => new AgentHour
            {
                ProfileId = group.Key.ProfileId,
                PoolId = group.Key.PoolId,
                PoolName = group.First().PoolName,
                AgentId = group.Key.AgentId,
                AgentName = group.First().AgentName,
                Hour = group.Key.Hour,
                Captures = group.Count(),
                Disabled = group.Count(snapshot => !snapshot.Enabled),
                Offline = group.Count(snapshot => snapshot.Enabled && snapshot.Status != "online"),
                Busy = group.Count(snapshot => snapshot.Enabled && snapshot.Status == "online" && snapshot.Busy),
                Idle = group.Count(snapshot => snapshot.Enabled && snapshot.Status == "online" && !snapshot.Busy),
            }));
        db.JobWaits.AddRange(waits ?? []);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static AgentSnapshot Agent(
        Guid profile, DateTimeOffset at, int agentId, string state, int poolId = 1, string? name = null) => new()
        {
            ProfileId = profile,
            PoolId = poolId,
            PoolName = poolId == 1 ? "Linux" : "Windows",
            AgentId = agentId,
            AgentName = name ?? $"agent-{agentId:00}",
            Status = state is "offline" ? "offline" : "online",
            Enabled = state is not "disabled",
            Busy = state is "busy",
            Version = "4.251.0",
            CapturedAt = at,
        };

    private static long _nextRequest = 1;

    private static JobWait Job(Guid profile, DateTimeOffset assignedAt, int? agentId, int poolId = 1, string? name = null) => new()
    {
        ProfileId = profile,
        PoolId = poolId,
        RequestId = Interlocked.Increment(ref _nextRequest),
        QueuedAt = assignedAt.AddSeconds(-5),
        AssignedAt = assignedAt,
        WaitSeconds = 5,
        AgentId = agentId,
        AgentName = agentId is null ? null : name ?? $"agent-{agentId:00}",
    };

    private async Task<JsonElement> GetAsync(string url)
    {
        using var client = Viewer();
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;
    }

    private async Task<JsonElement> FieldErrorsAsync(string url)
    {
        using var client = Viewer();
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement.GetProperty("errors");
    }

    private static double? Number(JsonElement element) => element.ValueKind == JsonValueKind.Null ? null : element.GetDouble();

    [Fact]
    public async Task The_timeline_averages_each_slices_snapshots_per_state_and_leaves_empty_slices_as_gaps()
    {
        var profile = await ProfileAsync();
        var first = new DateTimeOffset(2026, 11, 17, 9, 5, 0, TimeSpan.Zero);
        var second = first.AddSeconds(30);
        var third = first.AddSeconds(60);
        await StoreAsync(agents:
        [
            // Three captures in the last slice: busy 2, 1, 1 (average 1.3); idle 0, 1, 1 (0.7).
            Agent(profile, first, 1, "busy"), Agent(profile, first, 2, "busy"), Agent(profile, first, 3, "offline"), Agent(profile, first, 4, "disabled"),
            Agent(profile, second, 1, "busy"), Agent(profile, second, 2, "idle"), Agent(profile, second, 3, "offline"), Agent(profile, second, 4, "disabled"),
            Agent(profile, third, 1, "busy"), Agent(profile, third, 2, "idle"), Agent(profile, third, 3, "offline"), Agent(profile, third, 4, "disabled"),
            // One capture two slices earlier: only a disabled agent.
            Agent(profile, first.AddMinutes(-10), 1, "disabled"),
        ]);

        var body = await GetAsync($"/api/ops/agents/timeline?connectionId={profile}&range=1h");

        Assert.Equal("1h", body.GetProperty("range").GetString());
        Assert.Equal(300, body.GetProperty("sliceSeconds").GetInt32());
        var slices = body.GetProperty("slices");
        Assert.Equal(12, slices.GetArrayLength());
        Assert.Equal(first, slices[11].GetProperty("start").GetDateTimeOffset());
        var last = slices[11];
        Assert.Equal(1.3, Number(last.GetProperty("busy")));
        Assert.Equal(0.7, Number(last.GetProperty("idle")));
        Assert.Equal(1d, Number(last.GetProperty("offline")));
        Assert.Equal(1d, Number(last.GetProperty("disabled")));
        var earlier = slices[9];
        Assert.Equal((0d, 0d, 0d, 1d), (Number(earlier.GetProperty("busy")), Number(earlier.GetProperty("idle")), Number(earlier.GetProperty("offline")), Number(earlier.GetProperty("disabled"))));
        Assert.Equal(JsonValueKind.Null, slices[0].GetProperty("busy").ValueKind);
        Assert.Equal(JsonValueKind.Null, slices[10].GetProperty("idle").ValueKind);
        Assert.Equal(third, body.GetProperty("asOf").GetDateTimeOffset());
    }

    [Fact]
    public async Task Each_agent_has_one_state_as_on_the_donut_disabled_then_offline_then_busy()
    {
        var profile = await ProfileAsync();
        var at = _now.AddMinutes(-1);
        var offlineAndDisabled = Agent(profile, at, 1, "disabled");
        offlineAndDisabled.Status = "offline";
        var busyButOffline = Agent(profile, at, 2, "busy");
        busyButOffline.Status = "offline";
        var busyButDisabled = Agent(profile, at, 3, "busy");
        busyButDisabled.Enabled = false;
        await StoreAsync(agents: [offlineAndDisabled, busyButOffline, busyButDisabled]);

        var last = (await GetAsync($"/api/ops/agents/timeline?connectionId={profile}&range=1h")).GetProperty("slices")[11];

        Assert.Equal((0d, 0d, 1d, 2d), (Number(last.GetProperty("busy")), Number(last.GetProperty("idle")), Number(last.GetProperty("offline")), Number(last.GetProperty("disabled"))));
    }

    [Fact]
    public async Task The_timeline_covers_all_pools_or_the_chosen_one_and_defaults_to_24_hours()
    {
        var profile = await ProfileAsync("DefaultCollection", "Archive");
        var at = _now.AddMinutes(-1);
        await StoreAsync(agents: [Agent(profile, at, 1, "busy", poolId: 1), Agent(profile, at, 2, "busy", poolId: 2), Agent(profile, at, 3, "idle", poolId: 2)]);

        var all = await GetAsync($"/api/ops/agents/timeline?connectionId={profile}");
        var windows = await GetAsync($"/api/ops/agents/timeline?connectionId={profile}&range=24h&poolId=2");

        Assert.Equal("24h", all.GetProperty("range").GetString());
        Assert.Equal(24, all.GetProperty("slices").GetArrayLength());
        Assert.Equal(2d, Number(all.GetProperty("slices")[23].GetProperty("busy")));
        Assert.Equal(JsonValueKind.Null, all.GetProperty("poolId").ValueKind);
        Assert.Equal(2, windows.GetProperty("poolId").GetInt32());
        Assert.Equal((1d, 1d), (Number(windows.GetProperty("slices")[23].GetProperty("busy")), Number(windows.GetProperty("slices")[23].GetProperty("idle"))));
    }

    [Fact]
    public async Task The_day_and_week_read_the_hourly_summary_with_the_same_averages_and_shares()
    {
        var profile = await ProfileAsync();
        // Two captures in the hour before now: agent 1 busy then idle, agent 2 idle in both, agent 3 offline in both.
        var first = new DateTimeOffset(2026, 11, 17, 8, 10, 0, TimeSpan.Zero);
        var second = first.AddMinutes(30);
        await StoreAsync(agents:
        [
            Agent(profile, first, 1, "busy"), Agent(profile, first, 2, "idle"), Agent(profile, first, 3, "offline"),
            Agent(profile, second, 1, "idle"), Agent(profile, second, 2, "idle"), Agent(profile, second, 3, "offline"),
        ]);

        var day = await GetAsync($"/api/ops/agents/timeline?connectionId={profile}&range=24h");
        var week = await GetAsync($"/api/ops/agents/timeline?connectionId={profile}&range=7d");
        var load = await GetAsync($"/api/ops/agents/load?connectionId={profile}&range=7d");

        // The 08:00 hour is the day's slice 22 (the window ends with the 09:00 hour).
        var hour = day.GetProperty("slices")[22];
        Assert.Equal((0.5, 1.5, 1d, 0d), (Number(hour.GetProperty("busy")), Number(hour.GetProperty("idle")), Number(hour.GetProperty("offline")), Number(hour.GetProperty("disabled"))));
        Assert.Equal(second, day.GetProperty("asOf").GetDateTimeOffset());
        // The week's last 6-hour slice (06:00 to 12:00) holds the same two captures.
        var slice = week.GetProperty("slices")[27];
        Assert.Equal((0.5, 1.5), (Number(slice.GetProperty("busy")), Number(slice.GetProperty("idle"))));
        var shares = load.GetProperty("agents").EnumerateArray().ToDictionary(agent => agent.GetProperty("agentName").GetString()!, agent => Number(agent.GetProperty("busyShare")));
        Assert.Equal(0.5, shares["agent-01"]);
        Assert.Equal(0d, shares["agent-02"]);
        Assert.Null(shares["agent-03"]);
    }

    [Fact]
    public async Task A_connection_never_collected_has_only_gaps_and_no_as_of()
    {
        var profile = await ProfileAsync();

        var timeline = await GetAsync($"/api/ops/agents/timeline?connectionId={profile}&range=7d");
        var load = await GetAsync($"/api/ops/agents/load?connectionId={profile}&range=7d");

        Assert.Equal(28, timeline.GetProperty("slices").GetArrayLength());
        Assert.All(timeline.GetProperty("slices").EnumerateArray(), slice => Assert.Equal(JsonValueKind.Null, slice.GetProperty("busy").ValueKind));
        Assert.Equal(JsonValueKind.Null, timeline.GetProperty("asOf").ValueKind);
        Assert.Equal(0, load.GetProperty("agents").GetArrayLength());
        Assert.Equal((0, 0), (load.GetProperty("jobs").GetInt32(), load.GetProperty("notRecorded").GetInt32()));
    }

    [Fact]
    public async Task Load_counts_each_agents_jobs_and_busy_share_most_jobs_first()
    {
        var profile = await ProfileAsync();
        var at = _now.AddMinutes(-20);
        await StoreAsync(
            agents:
            [
                // agent-01: busy in 2 of 3 online snapshots (and one disabled, not counted). agent-02: idle in both.
                Agent(profile, at, 1, "busy"), Agent(profile, at.AddMinutes(1), 1, "busy"), Agent(profile, at.AddMinutes(2), 1, "idle"), Agent(profile, at.AddMinutes(3), 1, "disabled"),
                Agent(profile, at, 2, "idle"), Agent(profile, at.AddMinutes(1), 2, "idle"),
                // agent-03 was offline the whole time: no online snapshot, so no busy share.
                Agent(profile, at, 3, "offline"),
                // Outside the window: ignored.
                Agent(profile, _now.AddHours(-3), 2, "busy"),
            ],
            waits:
            [
                Job(profile, at, 2), Job(profile, at.AddMinutes(1), 2), Job(profile, at.AddMinutes(2), 2),
                Job(profile, at, 1),
                // An agent removed since: still listed, with its last known name.
                Job(profile, at.AddMinutes(4), 9, name: "retired-09"),
                // Recorded before F-084: no agent.
                Job(profile, at, null), Job(profile, at, null),
                Job(profile, _now.AddHours(-3), 1),
            ]);

        var body = await GetAsync($"/api/ops/agents/load?connectionId={profile}&range=1h");

        Assert.Equal((7, 2), (body.GetProperty("jobs").GetInt32(), body.GetProperty("notRecorded").GetInt32()));
        var agents = body.GetProperty("agents").EnumerateArray().ToList();
        Assert.Equal(["agent-02", "agent-01", "retired-09", "agent-03"], agents.Select(agent => agent.GetProperty("agentName").GetString()));
        Assert.Equal((3, 0d), (agents[0].GetProperty("jobs").GetInt32(), Number(agents[0].GetProperty("busyShare"))));
        Assert.Equal((1, 0.667), (agents[1].GetProperty("jobs").GetInt32(), Number(agents[1].GetProperty("busyShare"))));
        Assert.Equal(("Linux", 1), (agents[1].GetProperty("poolName").GetString(), agents[1].GetProperty("poolId").GetInt32()));
        Assert.Equal(JsonValueKind.Null, agents[2].GetProperty("busyShare").ValueKind);
        Assert.Equal(("Linux", 9), (agents[2].GetProperty("poolName").GetString(), agents[2].GetProperty("agentId").GetInt32()));
        Assert.Equal((0, JsonValueKind.Null), (agents[3].GetProperty("jobs").GetInt32(), agents[3].GetProperty("busyShare").ValueKind));
    }

    [Fact]
    public async Task Load_can_be_narrowed_to_one_pool()
    {
        var profile = await ProfileAsync();
        var at = _now.AddMinutes(-2);
        await StoreAsync(
            agents: [Agent(profile, at, 1, "busy", poolId: 1), Agent(profile, at, 2, "idle", poolId: 2)],
            waits: [Job(profile, at, 1, poolId: 1), Job(profile, at, 2, poolId: 2), Job(profile, at, null, poolId: 2)]);

        var body = await GetAsync($"/api/ops/agents/load?connectionId={profile}&range=1h&poolId=2");

        Assert.Equal(2, body.GetProperty("poolId").GetInt32());
        Assert.Equal((2, 1), (body.GetProperty("jobs").GetInt32(), body.GetProperty("notRecorded").GetInt32()));
        Assert.Equal(["agent-02"], body.GetProperty("agents").EnumerateArray().Select(agent => agent.GetProperty("agentName").GetString()));
    }

    [Fact]
    public async Task Other_connections_are_not_mixed_in()
    {
        var profile = await ProfileAsync();
        var other = await ProfileAsync();
        var at = _now.AddMinutes(-2);
        await StoreAsync(agents: [Agent(other, at, 1, "busy")], waits: [Job(other, at, 1)]);

        var load = await GetAsync($"/api/ops/agents/load?connectionId={profile}&range=1h");
        var timeline = await GetAsync($"/api/ops/agents/timeline?connectionId={profile}&range=1h");

        Assert.Equal(0, load.GetProperty("agents").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, timeline.GetProperty("slices")[11].GetProperty("busy").ValueKind);
    }

    [Theory]
    [InlineData("/api/ops/agents/timeline", "range=6h", "range")]
    [InlineData("/api/ops/agents/timeline", "range=forever", "range")]
    [InlineData("/api/ops/agents/load", "range=1H", "range")]
    [InlineData("/api/ops/agents/timeline", "poolId=abc", "poolId")]
    [InlineData("/api/ops/agents/load", "poolId=0", "poolId")]
    [InlineData("/api/ops/agents/load", "poolId=-3", "poolId")]
    public async Task An_unknown_range_or_a_bad_pool_is_a_field_error(string path, string query, string field)
    {
        var profile = await ProfileAsync();

        var errors = await FieldErrorsAsync($"{path}?connectionId={profile}&{query}");

        Assert.True(errors.TryGetProperty(field, out _), $"no error for {field}");
    }

    [Theory]
    [InlineData("/api/ops/agents/timeline")]
    [InlineData("/api/ops/agents/load")]
    public async Task A_missing_connection_is_a_field_error_and_an_unknown_one_is_404(string path)
    {
        Assert.True((await FieldErrorsAsync(path)).TryGetProperty("connectionId", out _));

        using var client = Viewer();
        using var response = await client.GetAsync($"{path}?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/ops/agents/timeline")]
    [InlineData("/api/ops/agents/load")]
    public async Task Viewers_may_read_with_an_etag_and_anonymous_requests_are_refused(string path)
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();

        using var read = await viewer.GetAsync($"{path}?connectionId={profile}", TestContext.Current.CancellationToken);
        using var refused = await anonymous.GetAsync($"{path}?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
