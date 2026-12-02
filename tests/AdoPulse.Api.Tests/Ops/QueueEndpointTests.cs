using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Ops;

/// <summary>F-031 criterion 2: GET /api/ops/queue and GET /api/ops/queue/waits.</summary>
[Trait("Category", "Integration")]
public sealed class QueueEndpointTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 11, 17, 9, 7, 30, TimeSpan.Zero);
    private static readonly DateTimeOffset _earlier = _now.AddSeconds(-60);
    private static readonly DateTimeOffset _latest = _now.AddSeconds(-30);

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));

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

    private async Task StoreAsync(IEnumerable<QueueSnapshot>? queues = null, IEnumerable<JobWait>? waits = null)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        db.QueueSnapshots.AddRange(queues ?? []);
        db.JobWaits.AddRange(waits ?? []);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static QueueSnapshot Queue(
        Guid profile, DateTimeOffset at, int poolId, string pool, int queued, int running, DateTimeOffset? oldest = null) => new()
        {
            ProfileId = profile,
            PoolId = poolId,
            PoolName = pool,
            Queued = queued,
            Running = running,
            OldestQueuedAt = oldest,
            CapturedAt = at,
        };

    private static long _nextRequest = 1;

    private static JobWait Wait(Guid profile, DateTimeOffset assignedAt, double seconds, int poolId = 1) => new()
    {
        ProfileId = profile,
        PoolId = poolId,
        RequestId = Interlocked.Increment(ref _nextRequest),
        QueuedAt = assignedAt.AddSeconds(-seconds),
        AssignedAt = assignedAt,
        WaitSeconds = seconds,
    };

    private async Task<JsonElement> GetAsync(string url)
    {
        using var client = Viewer();
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;
    }

    private async Task<JsonElement> FieldErrorsAsync(string url, HttpStatusCode expected = HttpStatusCode.BadRequest)
    {
        using var client = Viewer();
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(expected, response.StatusCode);
        return JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement.GetProperty("errors");
    }

    [Fact]
    public async Task The_queue_comes_from_the_latest_snapshot_per_pool()
    {
        var profile = await ProfileAsync();
        await StoreAsync(queues:
        [
            Queue(profile, _earlier, 1, "Linux", queued: 9, running: 9),
            Queue(profile, _latest, 1, "Linux", queued: 2, running: 3, oldest: _latest.AddSeconds(-95)),
            Queue(profile, _latest, 2, "Windows", queued: 0, running: 1),
        ]);

        var body = await GetAsync($"/api/ops/queue?connectionId={profile}");

        var pools = body.GetProperty("pools").EnumerateArray().ToList();
        Assert.Equal(["Linux", "Windows"], pools.Select(p => p.GetProperty("poolName").GetString()));
        var linux = pools[0];
        Assert.Equal((2, 3, 95d), (linux.GetProperty("queued").GetInt32(), linux.GetProperty("running").GetInt32(), linux.GetProperty("longestWaitSeconds").GetDouble()));
        Assert.Equal(_latest.AddSeconds(-95), linux.GetProperty("oldestQueuedAt").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, pools[1].GetProperty("longestWaitSeconds").ValueKind);
        var freshness = Assert.Single(body.GetProperty("freshness").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, freshness.GetProperty("collection").ValueKind);
        Assert.Equal(_latest, freshness.GetProperty("asOf").GetDateTimeOffset());
        Assert.Equal("never", freshness.GetProperty("collectorState").GetString());
    }

    [Fact]
    public async Task With_two_collections_the_queue_lists_each_pool_once_without_a_collection()
    {
        var profile = await ProfileAsync("DefaultCollection", "Archive");
        await StoreAsync(queues:
        [
            Queue(profile, _latest, 1, "Linux", queued: 2, running: 3),
            Queue(profile, _latest, 2, "Windows", queued: 1, running: 0),
        ]);

        var body = await GetAsync($"/api/ops/queue?connectionId={profile}");
        // A collection parameter is no longer a filter: it is ignored, and the same pools come back.
        var withCollection = await GetAsync($"/api/ops/queue?connectionId={profile}&collection=Archive");

        foreach (var result in new[] { body, withCollection })
        {
            var pools = result.GetProperty("pools").EnumerateArray().ToList();
            Assert.Equal([(1, 2), (2, 1)], pools.Select(pool => (pool.GetProperty("poolId").GetInt32(), pool.GetProperty("queued").GetInt32())));
            Assert.All(pools, pool => Assert.False(pool.TryGetProperty("collection", out _)));
            var freshness = Assert.Single(result.GetProperty("freshness").EnumerateArray());
            Assert.Equal(JsonValueKind.Null, freshness.GetProperty("collection").ValueKind);
            Assert.Equal(_latest, freshness.GetProperty("asOf").GetDateTimeOffset());
        }
    }

    [Fact]
    public async Task A_connection_never_collected_has_no_pools_and_no_as_of()
    {
        var profile = await ProfileAsync();

        var body = await GetAsync($"/api/ops/queue?connectionId={profile}");

        Assert.Empty(body.GetProperty("pools").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("freshness")[0].GetProperty("asOf").ValueKind);
    }

    [Fact]
    public async Task Waits_are_sliced_with_p50_and_p95_over_the_chosen_range()
    {
        var profile = await ProfileAsync();
        // 1h range: 5-minute slices, the last one 09:05 to 09:10.
        await StoreAsync(waits:
        [
            Wait(profile, new DateTimeOffset(2026, 11, 17, 9, 6, 0, TimeSpan.Zero), 10),
            Wait(profile, new DateTimeOffset(2026, 11, 17, 9, 7, 0, TimeSpan.Zero), 30),
            Wait(profile, new DateTimeOffset(2026, 11, 17, 9, 5, 0, TimeSpan.Zero), 50),
            Wait(profile, new DateTimeOffset(2026, 11, 17, 8, 12, 0, TimeSpan.Zero), 600),
            Wait(profile, new DateTimeOffset(2026, 11, 17, 8, 9, 59, TimeSpan.Zero), 9999), // before the window
        ]);

        var body = await GetAsync($"/api/ops/queue/waits?connectionId={profile}&range=1h");

        Assert.Equal(("1h", 300), (body.GetProperty("range").GetString(), body.GetProperty("sliceSeconds").GetInt32()));
        Assert.Equal(new DateTimeOffset(2026, 11, 17, 8, 10, 0, TimeSpan.Zero), body.GetProperty("from").GetDateTimeOffset());
        Assert.Equal(new DateTimeOffset(2026, 11, 17, 9, 10, 0, TimeSpan.Zero), body.GetProperty("to").GetDateTimeOffset());
        Assert.Equal(4, body.GetProperty("jobs").GetInt32());
        var slices = body.GetProperty("slices").EnumerateArray().ToList();
        Assert.Equal(12, slices.Count);
        Assert.Equal((1, 600d, 600d), Slice(slices[0]));
        Assert.Equal(0, slices[1].GetProperty("jobs").GetInt32());
        Assert.Equal(JsonValueKind.Null, slices[1].GetProperty("p50Seconds").ValueKind);
        Assert.Equal(JsonValueKind.Null, slices[1].GetProperty("p95Seconds").ValueKind);
        Assert.Equal((3, 30d, 50d), Slice(slices[11]));

        static (int, double, double) Slice(JsonElement slice) =>
            (slice.GetProperty("jobs").GetInt32(), slice.GetProperty("p50Seconds").GetDouble(), slice.GetProperty("p95Seconds").GetDouble());
    }

    [Fact]
    public async Task The_range_defaults_to_24_hours()
    {
        var profile = await ProfileAsync();

        var body = await GetAsync($"/api/ops/queue/waits?connectionId={profile}");

        Assert.Equal(("24h", 3600, 24), (body.GetProperty("range").GetString(), body.GetProperty("sliceSeconds").GetInt32(), body.GetProperty("slices").GetArrayLength()));
        Assert.Equal(0, body.GetProperty("jobs").GetInt32());
    }

    [Fact]
    public async Task Waits_can_be_narrowed_to_one_pool()
    {
        var profile = await ProfileAsync();
        await StoreAsync(waits: [Wait(profile, _now.AddMinutes(-1), 10, poolId: 1), Wait(profile, _now.AddMinutes(-1), 80, poolId: 2)]);

        var all = await GetAsync($"/api/ops/queue/waits?connectionId={profile}&range=1h");
        var windows = await GetAsync($"/api/ops/queue/waits?connectionId={profile}&range=1h&poolId=2");

        Assert.Equal(2, all.GetProperty("jobs").GetInt32());
        Assert.Equal(1, windows.GetProperty("jobs").GetInt32());
        Assert.Equal(2, windows.GetProperty("poolId").GetInt32());
        Assert.Equal(80d, windows.GetProperty("slices")[11].GetProperty("p50Seconds").GetDouble());
    }

    [Fact]
    public async Task Other_connections_are_not_mixed_in_and_a_collection_parameter_is_ignored()
    {
        var profile = await ProfileAsync("DefaultCollection", "Other");
        var other = Guid.NewGuid();
        await StoreAsync(waits:
        [
            Wait(profile, _now.AddMinutes(-1), 10),
            Wait(profile, _now.AddMinutes(-1), 20, poolId: 2),
            Wait(other, _now.AddMinutes(-1), 30),
        ]);

        var all = await GetAsync($"/api/ops/queue/waits?connectionId={profile}&range=1h");
        var withCollection = await GetAsync($"/api/ops/queue/waits?connectionId={profile}&range=1h&collection=Other");

        Assert.Equal(2, all.GetProperty("jobs").GetInt32());
        Assert.Equal(2, withCollection.GetProperty("jobs").GetInt32());
        var freshness = Assert.Single(all.GetProperty("freshness").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, freshness.GetProperty("collection").ValueKind);
    }

    [Theory]
    [InlineData("2h")]
    [InlineData("1H")]
    [InlineData("forever")]
    public async Task An_unknown_range_is_a_field_error(string range)
    {
        var profile = await ProfileAsync();

        var errors = await FieldErrorsAsync($"/api/ops/queue/waits?connectionId={profile}&range={range}");

        Assert.Contains("1h, 6h, 24h, 7d", errors.GetProperty("range")[0].GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_pools_waits_need_no_collection_in_a_connection_with_two_collections()
    {
        var profile = await ProfileAsync("DefaultCollection", "Archive");
        await StoreAsync(waits: [Wait(profile, _now.AddMinutes(-1), 10, poolId: 1), Wait(profile, _now.AddMinutes(-1), 80, poolId: 2)]);

        var body = await GetAsync($"/api/ops/queue/waits?connectionId={profile}&range=1h&poolId=1");

        Assert.Equal(1, body.GetProperty("poolId").GetInt32());
        Assert.Equal(1, body.GetProperty("jobs").GetInt32());
        Assert.Equal(10d, body.GetProperty("slices")[11].GetProperty("p50Seconds").GetDouble());
    }

    [Theory]
    [InlineData("/api/ops/queue")]
    [InlineData("/api/ops/queue/waits")]
    public async Task A_missing_connection_is_a_field_error_and_an_unknown_one_is_404(string path)
    {
        Assert.True((await FieldErrorsAsync(path)).TryGetProperty("connectionId", out _));

        using var client = Viewer();
        using var response = await client.GetAsync($"{path}?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/ops/queue")]
    [InlineData("/api/ops/queue/waits")]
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
