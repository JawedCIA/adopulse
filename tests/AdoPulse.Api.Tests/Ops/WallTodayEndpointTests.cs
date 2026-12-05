using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Ops;

/// <summary>F-086 criterion 3: GET /api/ops/wall/today, the wall's figures for today and the last hour.</summary>
[Trait("Category", "Integration")]
public sealed class WallTodayEndpointTests : IDisposable
{
    private const string Path = "/api/ops/wall/today";
    private static readonly DateTimeOffset _now = new(2026, 12, 4, 9, 40, 0, TimeSpan.Zero);

    // The viewer's local midnight in India (UTC+05:30), so "today" starts half way through an hour in UTC.
    private const string Since = "2026-12-03T18:30:00Z";

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));

    public void Dispose() => _api.Dispose();

    private HttpClient Viewer() => _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

    private static int _nextProfile;

    private async Task<Guid> ProfileAsync(params string[] collections)
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, new
        {
            name = $"Wall ADO {Interlocked.Increment(ref _nextProfile)}",
            kind = "Server",
            baseUrl = "https://ado.example.local/tfs",
            collections = collections.Length == 0 ? ["DefaultCollection"] : collections,
            apiVersion = "7.0",
            authMode = "Pat",
            secret = "example-pat-for-tests-only",
        });
        return profile.Id;
    }

    private static UserActivity Activity(Guid profile, string person, DateTimeOffset hour, string kind = UserActivity.Build, string collection = "DefaultCollection") => new()
    {
        ProfileId = profile,
        Collection = collection,
        Project = "Platform",
        Hour = hour,
        Kind = kind,
        PersonId = person,
        DisplayName = $"Person {person}",
        Account = $"CONTOSO\\{person}",
        Count = 3,
    };

    private static EnvironmentDeployment Deployment(Guid profile, long id, string environment, DateTimeOffset finished, string result = "succeeded") => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        Project = "Platform",
        EnvironmentId = 4,
        Environment = environment,
        RecordId = id,
        PipelineId = 12,
        Pipeline = $"Deploy {id}",
        Result = result,
        QueueTime = finished.AddMinutes(-10),
        StartTime = finished.AddMinutes(-9),
        FinishTime = finished,
    };

    private async Task StoreAsync(Guid profile, UserActivity[] activity, EnvironmentDeployment[] deployments, bool usageRead = true, bool deploymentsRead = true)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        db.UserActivities.AddRange(activity);
        db.EnvironmentDeployments.AddRange(deployments);
        if (usageRead)
        {
            db.UsageScans.Add(new UsageScan
            {
                ProfileId = profile,
                Collection = "DefaultCollection",
                Project = "Platform",
                Kind = UserActivity.Build,
                Since = _now.AddMinutes(-5),
                ReadAt = _now.AddMinutes(-5),
            });
        }
        if (deploymentsRead)
        {
            db.EnvironmentScans.Add(new EnvironmentScan
            {
                ProfileId = profile,
                Collection = "DefaultCollection",
                Project = "Platform",
                EnvironmentId = 4,
                Environment = "Production",
                ReadAt = _now.AddMinutes(-2),
            });
        }
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private async Task<JsonElement> GetAsync(string url)
    {
        using var client = Viewer();
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;
    }

    [Fact]
    public async Task Counts_people_active_in_this_hour_and_the_last_and_since_the_viewers_midnight_each_person_once()
    {
        var profile = await ProfileAsync();
        var other = await ProfileAsync();
        await StoreAsync(profile,
            [
                Activity(profile, "a", new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero)),
                Activity(profile, "a", new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero), UserActivity.WorkItem),
                Activity(profile, "a", new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.Zero)),
                Activity(profile, "b", new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.Zero)),
                Activity(profile, "c", new DateTimeOffset(2026, 12, 4, 7, 0, 0, TimeSpan.Zero)),
                // The hour that holds the viewer's midnight counts for today; the hour before does not.
                Activity(profile, "d", new DateTimeOffset(2026, 12, 3, 18, 0, 0, TimeSpan.Zero)),
                Activity(profile, "e", new DateTimeOffset(2026, 12, 3, 17, 0, 0, TimeSpan.Zero)),
                Activity(other, "f", new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero)),
            ],
            []);

        var body = await GetAsync($"{Path}?connectionId={profile}&since={Since}");

        Assert.Equal((2, 4), (body.GetProperty("activeUsersLastHour").GetInt32(), body.GetProperty("activeUsersToday").GetInt32()));
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 18, 30, 0, TimeSpan.Zero), body.GetProperty("since").GetDateTimeOffset());
        var freshness = Assert.Single(body.GetProperty("freshness").EnumerateArray());
        Assert.Equal(_now.AddMinutes(-5), freshness.GetProperty("asOf").GetDateTimeOffset());
    }

    [Fact]
    public async Task Counts_production_deployments_finished_since_the_viewers_midnight_as_the_Overview_does()
    {
        var profile = await ProfileAsync();
        await StoreAsync(profile, [],
            [
                Deployment(profile, 1, "Production", new DateTimeOffset(2026, 12, 3, 19, 0, 0, TimeSpan.Zero)),
                Deployment(profile, 2, "prod-eu", new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero), "failed"),
                Deployment(profile, 3, "Production", new DateTimeOffset(2026, 12, 3, 18, 0, 0, TimeSpan.Zero)),
                Deployment(profile, 4, "Production", new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.Zero), "canceled"),
                Deployment(profile, 5, "Staging", new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.Zero)),
            ]);

        var body = await GetAsync($"{Path}?connectionId={profile}&since={Since}");

        Assert.Equal(2, body.GetProperty("productionDeploymentsToday").GetInt32());
        Assert.Equal(_now.AddMinutes(-2), body.GetProperty("deploymentsAsOf").GetDateTimeOffset());
    }

    [Fact]
    public async Task Figures_never_collected_are_null_not_zero()
    {
        var profile = await ProfileAsync();
        await StoreAsync(profile, [], [], usageRead: false, deploymentsRead: false);

        var body = await GetAsync($"{Path}?connectionId={profile}&since={Since}");

        Assert.Equal(JsonValueKind.Null, body.GetProperty("activeUsersLastHour").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("activeUsersToday").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("productionDeploymentsToday").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("deploymentsAsOf").ValueKind);
        Assert.Equal("never", Assert.Single(body.GetProperty("freshness").EnumerateArray()).GetProperty("collectorState").GetString());
    }

    [Fact]
    public async Task Sends_counts_only_never_who_was_active()
    {
        var profile = await ProfileAsync();
        await StoreAsync(profile, [Activity(profile, "a", new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero))], []);
        using var client = Viewer();

        using var response = await client.GetAsync($"{Path}?connectionId={profile}&since={Since}", TestContext.Current.CancellationToken);
        var text = await TestApi.BodyAsync(response);

        Assert.DoesNotContain("Person a", text, StringComparison.Ordinal);
        Assert.DoesNotContain("CONTOSO", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("&since=yesterday")]
    [InlineData("&since=2026-12-03T08:00:00Z")]
    [InlineData("&since=2026-12-04T10:00:00Z")]
    public async Task A_missing_unreadable_too_old_or_future_since_is_a_field_error(string since)
    {
        var profile = await ProfileAsync();
        using var client = Viewer();

        using var response = await client.GetAsync($"{Path}?connectionId={profile}{since}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement.GetProperty("errors").TryGetProperty("since", out _));
    }

    [Fact]
    public async Task A_missing_connection_is_a_field_error_and_an_unknown_one_is_404()
    {
        using var client = Viewer();
        var token = TestContext.Current.CancellationToken;

        using var missing = await client.GetAsync($"{Path}?since={Since}", token);
        using var unknown = await client.GetAsync($"{Path}?connectionId={Guid.NewGuid()}&since={Since}", token);

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.True(JsonDocument.Parse(await TestApi.BodyAsync(missing)).RootElement.GetProperty("errors").TryGetProperty("connectionId", out _));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Viewers_may_read_with_an_etag_and_anonymous_requests_are_refused()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();

        using var read = await viewer.GetAsync($"{Path}?connectionId={profile}&since={Since}", TestContext.Current.CancellationToken);
        using var refused = await anonymous.GetAsync($"{Path}?connectionId={profile}&since={Since}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
