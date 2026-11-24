using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Ops;

/// <summary>F-070 criterion 1: the Overview timeline, one point per minute from collected data, gaps never zero.</summary>
[Trait("Category", "Integration")]
public sealed class TimelineEndpointTests : IDisposable
{
    // 12:00:30, so the current minute is 12:00 and the window of 15 minutes starts at 11:46.
    private static readonly DateTimeOffset _now = new(2026, 11, 24, 12, 0, 30, TimeSpan.Zero);
    private static readonly string[] _one = ["DefaultCollection"];
    private static readonly string[] _two = ["DefaultCollection", "Archive"];

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));
    private int _next;

    public void Dispose() => _api.Dispose();

    private HttpClient Viewer() => _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

    private async Task<Guid> ProfileAsync(string[]? collections = null)
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, new
        {
            name = "Prod ADO",
            kind = "Server",
            baseUrl = "https://ado.example.local/tfs",
            collections = collections ?? _one,
            apiVersion = "7.0",
            authMode = "Pat",
            secret = "example-pat-for-tests-only",
        });
        return profile.Id;
    }

    private async Task StoreAsync(params object[] rows)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        foreach (var row in rows)
        {
            db.Add(row);
        }
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>The minute <paramref name="minutesAgo"/> before now's minute, plus <paramref name="seconds"/>.</summary>
    private static DateTimeOffset At(int minutesAgo, int seconds = 10) => new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero).AddMinutes(-minutesAgo).AddSeconds(seconds);

    private AgentSnapshot Agent(Guid profile, DateTimeOffset at, string status, bool busy, string collection = "DefaultCollection") => new()
    {
        ProfileId = profile,
        Collection = collection,
        PoolId = 1,
        PoolName = "Linux",
        AgentId = ++_next,
        AgentName = $"agent-{_next}",
        Status = status,
        Enabled = true,
        Busy = busy,
        Version = "3.230.0",
        CapturedAt = at,
    };

    private static QueueSnapshot Queue(Guid profile, DateTimeOffset at, int queued, int pool = 1, string collection = "DefaultCollection") => new()
    {
        ProfileId = profile,
        Collection = collection,
        PoolId = pool,
        PoolName = $"Pool {pool}",
        Queued = queued,
        CapturedAt = at,
    };

    private static BuildsCapture Capture(Guid profile, DateTimeOffset at, int running, string collection = "DefaultCollection") => new()
    {
        ProfileId = profile,
        Collection = collection,
        CapturedAt = at,
        Running = running,
    };

    private CompletedBuild Run(Guid profile, DateTimeOffset finished, string result) => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        ProjectName = "Platform",
        BuildId = ++_next,
        DefinitionId = 7,
        DefinitionName = "CI",
        BuildNumber = $"2026.{_next}",
        FinishTime = finished,
        Result = result,
    };

    private JobWait Wait(Guid profile, DateTimeOffset assigned, double seconds) => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        PoolId = 1,
        RequestId = ++_next,
        QueuedAt = assigned.AddSeconds(-seconds),
        AssignedAt = assigned,
        WaitSeconds = seconds,
    };

    private static async Task<JsonElement> GetAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        var text = await TestApi.BodyAsync(response);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private static JsonElement Point(JsonElement body, int minutesAgo) =>
        body.GetProperty("points").EnumerateArray().Single(point => point.GetProperty("minute").GetDateTimeOffset() == At(minutesAgo, 0));

    private static int? Number(JsonElement point, string name) =>
        point.GetProperty(name).ValueKind == JsonValueKind.Null ? null : point.GetProperty(name).GetInt32();

    [Fact]
    public async Task Each_minute_has_its_last_capture_of_queue_agents_and_running_with_runs_finished_and_the_p95_wait()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            // Minute -3: two agent captures; the last (at :40) counts: one busy, one idle, one offline.
            Agent(profile, At(3, 10), "online", busy: false), Agent(profile, At(3, 10), "online", busy: false),
            Agent(profile, At(3, 40), "online", busy: true), Agent(profile, At(3, 40), "online", busy: false), Agent(profile, At(3, 40), "offline", busy: false),
            // Two pools in one queue capture add up; an earlier capture in the minute is replaced by the later one.
            Queue(profile, At(3, 5), 9), Queue(profile, At(3, 35), 4), Queue(profile, At(3, 35), 2, pool: 2),
            Capture(profile, At(3, 20), 6), Capture(profile, At(3, 50), 7),
            Run(profile, At(3, 15), "succeeded"), Run(profile, At(3, 25), "succeeded"), Run(profile, At(3, 30), "failed"),
            Run(profile, At(3, 35), "partiallySucceeded"), Run(profile, At(3, 45), "canceled"),
            Wait(profile, At(3, 10), 60), Wait(profile, At(3, 20), 120), Wait(profile, At(3, 30), 600),
            // Minute -1: a builds capture with nothing finishing: zero runs, not a gap.
            Capture(profile, At(1, 20), 3));
        using var viewer = Viewer();

        var body = await GetAsync(viewer, $"/api/ops/overview/timeline?connectionId={profile}&minutes=15");

        Assert.Equal(15, body.GetProperty("points").GetArrayLength());
        Assert.Equal(At(14, 0), body.GetProperty("points")[0].GetProperty("minute").GetDateTimeOffset());
        Assert.Equal(At(0, 0), body.GetProperty("points")[14].GetProperty("minute").GetDateTimeOffset());
        var point = Point(body, 3);
        Assert.Equal(((int?)6, (int?)1, (int?)1, (int?)1, (int?)7), (Number(point, "queued"), Number(point, "busy"), Number(point, "idle"), Number(point, "offline"), Number(point, "running")));
        Assert.Equal(((int?)2, (int?)2), (Number(point, "succeeded"), Number(point, "failed")));
        Assert.Equal(600, point.GetProperty("p95WaitSeconds").GetDouble());
        var quiet = Point(body, 1);
        Assert.Equal(((int?)null, (int?)null, (int?)3, (int?)0, (int?)0), (Number(quiet, "queued"), Number(quiet, "busy"), Number(quiet, "running"), Number(quiet, "succeeded"), Number(quiet, "failed")));
        Assert.Equal(JsonValueKind.Null, quiet.GetProperty("p95WaitSeconds").ValueKind);
        Assert.Equal(At(1, 20), body.GetProperty("asOf").GetDateTimeOffset());
    }

    [Fact]
    public async Task A_minute_without_any_capture_is_a_gap_and_runs_are_a_gap_without_builds_data()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Agent(profile, At(5), "online", busy: true), Queue(profile, At(5), 1));
        using var viewer = Viewer();

        var body = await GetAsync(viewer, $"/api/ops/overview/timeline?connectionId={profile}&minutes=15");

        var gap = Point(body, 4);
        foreach (var name in new[] { "queued", "busy", "idle", "offline", "running", "succeeded", "failed" })
        {
            Assert.Equal(JsonValueKind.Null, gap.GetProperty(name).ValueKind);
        }
        // No builds capture at all in the window: runs are unknown, not zero.
        Assert.Equal(JsonValueKind.Null, Point(body, 5).GetProperty("succeeded").ValueKind);
    }

    [Fact]
    public async Task With_nothing_collected_every_point_is_a_gap()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();

        var body = await GetAsync(viewer, $"/api/ops/overview/timeline?connectionId={profile}");

        Assert.Equal(60, body.GetProperty("points").GetArrayLength());
        Assert.All(body.GetProperty("points").EnumerateArray(), point => Assert.Equal(JsonValueKind.Null, point.GetProperty("busy").ValueKind));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("asOf").ValueKind);
    }

    [Fact]
    public async Task Collections_add_up_and_the_collection_filter_keeps_to_one()
    {
        var profile = await ProfileAsync(_two);
        await StoreAsync(
            Agent(profile, At(2), "online", busy: true), Agent(profile, At(2), "online", busy: true, collection: "Archive"),
            Capture(profile, At(2), 2), Capture(profile, At(2), 5, "Archive"),
            Queue(profile, At(2), 1), Queue(profile, At(2), 3, collection: "Archive"));
        using var viewer = Viewer();

        var all = Point(await GetAsync(viewer, $"/api/ops/overview/timeline?connectionId={profile}&minutes=15"), 2);
        var archive = Point(await GetAsync(viewer, $"/api/ops/overview/timeline?connectionId={profile}&collection=Archive&minutes=15"), 2);

        Assert.Equal(((int?)2, (int?)7, (int?)4), (Number(all, "busy"), Number(all, "running"), Number(all, "queued")));
        Assert.Equal(((int?)1, (int?)5, (int?)3), (Number(archive, "busy"), Number(archive, "running"), Number(archive, "queued")));
    }

    [Theory]
    [InlineData("minutes=14", "minutes")]
    [InlineData("minutes=181", "minutes")]
    [InlineData("collection=Nope", "collection")]
    public async Task Bad_input_is_a_field_error(string query, string field)
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();

        using var response = await viewer.GetAsync($"/api/ops/overview/timeline?connectionId={profile}&{query}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains($"\"{field}\"", await TestApi.BodyAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_connection_is_404_anonymous_is_refused_and_viewers_get_an_etag()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();

        using var unknown = await viewer.GetAsync($"/api/ops/overview/timeline?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);
        using var read = await viewer.GetAsync($"/api/ops/overview/timeline?connectionId={profile}", TestContext.Current.CancellationToken);
        using var refused = await anonymous.GetAsync($"/api/ops/overview/timeline?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
