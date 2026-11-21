using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Platform;

/// <summary>F-051 criterion 3: GET /api/platform/health.</summary>
[Trait("Category", "Integration")]
public sealed class PlatformHealthEndpointTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 11, 21, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] _collections = ["DefaultCollection"];

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));

    public void Dispose() => _api.Dispose();

    private HttpClient Viewer() => _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

    private async Task<Guid> ProfileAsync()
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, new
        {
            name = "Prod ADO",
            kind = "Server",
            baseUrl = "https://ado.example.local/tfs",
            collections = _collections,
            apiVersion = "7.0",
            authMode = "Pat",
            secret = "example-pat-for-tests-only",
        });
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        var stored = await db.ConnectionProfiles.SingleAsync(candidate => candidate.Id == profile.Id, TestContext.Current.CancellationToken);
        stored.ProbedAt = _now.AddHours(-1);
        stored.ProbeAreas = [new ProbeArea { Area = "core", Status = "available" }, new ProbeArea { Area = "analytics", Status = "notAvailable" }];
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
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

    private static PlatformCheck Check(Guid profile, int minutesAgo, string outcome = "success", long ms = 120) => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        CheckedAt = _now.AddMinutes(-minutesAgo),
        Outcome = outcome,
        DurationMilliseconds = ms,
    };

    /// <summary>Checks once a minute, newest last, all successful unless listed.</summary>
    private static PlatformCheck[] Checks(Guid profile, int count, params string[] newestOutcomes) =>
        [.. Enumerable.Range(0, count).Select(index =>
        {
            var fromNewest = count - 1 - index;
            return Check(profile, fromNewest + 1, fromNewest < newestOutcomes.Length ? newestOutcomes[newestOutcomes.Length - 1 - fromNewest] : "success");
        })];

    private static PlatformMinute Minute(Guid profile, int minutesAgo, string area = "build", int successes = 10, int serverErrors = 0,
        int clientErrors = 0, int throttled = 0, int[]? latency = null, long max = 240) => new()
        {
            ProfileId = profile,
            Minute = _now.AddMinutes(-minutesAgo),
            Area = area,
            Successes = successes,
            ServerErrors = serverErrors,
            ClientErrors = clientErrors,
            Throttled = throttled,
            TotalMilliseconds = 1500,
            MaxMilliseconds = max,
            Latency = latency ?? [0, 5, 5, 0, 0, 0, 0, 0, 0],
        };

    private async Task<JsonElement> GetAsync(string url)
    {
        using var client = Viewer();
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;
    }

    private static int? Int(JsonElement element, string name) =>
        element.GetProperty(name).ValueKind == JsonValueKind.Null ? null : element.GetProperty(name).GetInt32();

    [Fact]
    public async Task Up_with_availability_last_contact_and_percentiles_from_the_latency_buckets()
    {
        var profile = await ProfileAsync();
        await StoreAsync([.. Checks(profile, 10), Minute(profile, 3), Minute(profile, 2, "wit", successes: 8, clientErrors: 2,
            latency: [8, 2, 0, 0, 0, 0, 0, 0, 0], max: 90)]);

        var body = await GetAsync($"/api/platform/health?connectionId={profile}");

        Assert.Equal(("24h", "up", "closed"), (body.GetProperty("window").GetString(), body.GetProperty("status").GetString(), body.GetProperty("breaker").GetString()));
        Assert.Empty(body.GetProperty("reasons").EnumerateArray());
        Assert.Equal((1.0, 10, 0), (body.GetProperty("availability").GetDouble(), body.GetProperty("checks").GetInt32(), body.GetProperty("failedChecks").GetInt32()));
        Assert.Equal(_now.AddMinutes(-1), body.GetProperty("lastContact").GetDateTimeOffset());
        var build = body.GetProperty("areas").EnumerateArray().Single(area => area.GetProperty("area").GetString() == "build");
        // Ten requests: five up to 100 ms, five up to 250 ms; the 95th is capped at the longest seen.
        Assert.Equal((10, 100, 240, 240), (build.GetProperty("requests").GetInt32(), Int(build, "p50Ms"), Int(build, "p95Ms"), Int(build, "maxMs")));
        var overall = body.GetProperty("overall");
        // A client error means the server answered: it is not counted against it.
        Assert.Equal((20, 0, 0.0), (overall.GetProperty("requests").GetInt32(), overall.GetProperty("errors").GetInt32(), overall.GetProperty("errorRate").GetDouble()));
        Assert.Equal(["core:available", "analytics:notAvailable"],
            body.GetProperty("probeAreas").EnumerateArray().Select(area => $"{area.GetProperty("area").GetString()}:{area.GetProperty("status").GetString()}"));
        Assert.Equal(_now.AddMinutes(-1), Assert.Single(body.GetProperty("freshness").EnumerateArray()).GetProperty("asOf").GetDateTimeOffset());
    }

    [Fact]
    public async Task Down_when_the_last_three_checks_failed()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Checks(profile, 8, "serverError", "timeout", "networkError"));

        var body = await GetAsync($"/api/platform/health?connectionId={profile}");

        Assert.Equal("down", body.GetProperty("status").GetString());
        Assert.Contains("The last 3 checks failed.", body.GetProperty("reasons").EnumerateArray().Select(reason => reason.GetString()));
        Assert.Equal((5.0 / 8, 3), (body.GetProperty("availability").GetDouble(), body.GetProperty("failedChecks").GetInt32()));
        Assert.Equal(_now.AddMinutes(-4), body.GetProperty("lastContact").GetDateTimeOffset());
    }

    [Fact]
    public async Task Down_when_the_circuit_breaker_is_open()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Checks(profile, 8, "circuitOpen"));

        var body = await GetAsync($"/api/platform/health?connectionId={profile}");

        Assert.Equal(("down", "open"), (body.GetProperty("status").GetString(), body.GetProperty("breaker").GetString()));
        Assert.Contains("Calls are paused after repeated failures.", body.GetProperty("reasons").EnumerateArray().Select(reason => reason.GetString()));
    }

    [Theory]
    [InlineData("availability", "Availability over the last 15 minutes is under 99%.")]
    [InlineData("p95", "Response time (p95) over the last 15 minutes is over 2 seconds.")]
    [InlineData("errors", "More than 5% of requests over the last 15 minutes failed.")]
    public async Task Degraded_when_the_last_15_minutes_fall_short(string rule, string reason)
    {
        var profile = await ProfileAsync();
        var rows = new List<object>(Checks(profile, 14));
        switch (rule)
        {
            case "availability":
                rows.Add(Check(profile, 7, "serverError"));
                break;
            case "p95":
                // Most requests are quick (p50 about 100 ms); the slowest one in ten takes 4 s.
                rows.Add(Minute(profile, 5, latency: [0, 9, 0, 0, 0, 0, 1, 0, 0], max: 4000));
                break;
            default:
                rows.Add(Minute(profile, 5, successes: 9, serverErrors: 1));
                break;
        }
        // Problems older than 15 minutes do not count.
        rows.Add(Check(profile, 40, "serverError"));
        rows.Add(Minute(profile, 40, serverErrors: 10, latency: [0, 0, 0, 0, 0, 0, 0, 0, 20], max: 30_000));
        await StoreAsync([.. rows]);

        var body = await GetAsync($"/api/platform/health?connectionId={profile}");

        Assert.Equal("degraded", body.GetProperty("status").GetString());
        Assert.Equal([reason], body.GetProperty("reasons").EnumerateArray().Select(text => text.GetString()));
    }

    [Fact]
    public async Task Two_good_checks_after_a_failure_are_not_down()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Checks(profile, 14, "serverError", "success", "success"));

        var body = await GetAsync($"/api/platform/health?connectionId={profile}");

        Assert.Equal("degraded", body.GetProperty("status").GetString());
        Assert.Equal(["Availability over the last 15 minutes is under 99%."], body.GetProperty("reasons").EnumerateArray().Select(text => text.GetString()));
    }

    [Theory]
    [InlineData("1h", 12, 5)]
    [InlineData("24h", 288, 5)]
    [InlineData("7d", 168, 60)]
    public async Task The_timeline_has_one_point_per_bucket_ending_now(string window, int points, int minutes)
    {
        var profile = await ProfileAsync();
        await StoreAsync(Minute(profile, 3, serverErrors: 2), Check(profile, 3), Check(profile, 2, "serverError"));

        var body = await GetAsync($"/api/platform/health?connectionId={profile}&window={window}");

        var timeline = body.GetProperty("timeline").EnumerateArray().ToList();
        Assert.Equal(points, timeline.Count);
        Assert.Equal(_now.AddMinutes(-minutes), timeline[^1].GetProperty("start").GetDateTimeOffset());
        Assert.Equal((12, 2, 0.5), (timeline[^1].GetProperty("requests").GetInt32(), timeline[^1].GetProperty("errors").GetInt32(),
            timeline[^1].GetProperty("availability").GetDouble()));
        Assert.Equal(JsonValueKind.Null, timeline[0].GetProperty("p95Ms").ValueKind);
    }

    [Fact]
    public async Task Projects_stuck_for_more_than_30_minutes_are_listed()
    {
        var profile = await ProfileAsync();
        PendingProject Pending(string name, string state, DateTimeOffset? updated) => new()
        {
            ProfileId = profile,
            Collection = "DefaultCollection",
            ProjectId = Guid.NewGuid().ToString(),
            Name = name,
            State = state,
            LastUpdateTime = updated,
            SeenAt = _now.AddMinutes(-1),
        };
        await StoreAsync(Check(profile, 1), Pending("Migration Sandbox", "createPending", _now.AddHours(-3)),
            Pending("Brand New", "new", _now.AddMinutes(-10)), Pending("No Time", "deleting", null));

        var stuck = (await GetAsync($"/api/platform/health?connectionId={profile}")).GetProperty("stuckProjects").EnumerateArray().ToList();

        var project = Assert.Single(stuck);
        Assert.Equal(("DefaultCollection", "Migration Sandbox", "createPending", _now.AddHours(-3)), (project.GetProperty("collection").GetString(),
            project.GetProperty("name").GetString(), project.GetProperty("state").GetString(), project.GetProperty("lastUpdateTime").GetDateTimeOffset()));
    }

    [Fact]
    public async Task A_connection_never_checked_is_unknown_with_nothing_measured()
    {
        var profile = await ProfileAsync();

        var body = await GetAsync($"/api/platform/health?connectionId={profile}");

        Assert.Equal(("unknown", "unknown"), (body.GetProperty("status").GetString(), body.GetProperty("breaker").GetString()));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("availability").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("lastContact").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("overall").GetProperty("p95Ms").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("freshness")[0].GetProperty("asOf").ValueKind);
    }

    [Theory]
    [InlineData("window=30d", "window")]
    [InlineData("collection=Nope", "collection")]
    public async Task Bad_input_is_a_field_error(string query, string field)
    {
        var profile = await ProfileAsync();
        using var client = Viewer();

        using var response = await client.GetAsync($"/api/platform/health?connectionId={profile}&{query}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains($"\"{field}\"", await TestApi.BodyAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_connection_is_404_anonymous_is_refused_and_viewers_get_an_etag()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();

        using var unknown = await viewer.GetAsync($"/api/platform/health?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);
        using var read = await viewer.GetAsync($"/api/platform/health?connectionId={profile}", TestContext.Current.CancellationToken);
        using var refused = await anonymous.GetAsync($"/api/platform/health?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
