using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Insights;

/// <summary>F-042 criteria 2 and 3: GET /api/insights/tests.</summary>
[Trait("Category", "Integration")]
public sealed class TestsEndpointTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] _collections = ["DefaultCollection"];

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));

    private int _nextRun = 100;

    public void Dispose() => _api.Dispose();

    private HttpClient Viewer() => _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

    private async Task<Guid> ProfileAsync(bool analytics = true)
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
        var stored = await db.ConnectionProfiles.FindAsync([profile.Id], TestContext.Current.CancellationToken);
        stored!.ProbeAreas = analytics ? [new ProbeArea { Area = "analytics", Status = "available" }] : [new ProbeArea { Area = "analytics", Status = "notAvailable" }];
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

    private static TestsScan Scan(Guid profile, string project = "Platform") => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        Project = project,
        UpdatedSince = _now.AddMinutes(-10),
        ReadThroughAt = _now.AddMinutes(-1),
    };

    private TestRunRecord Run(Guid profile, double daysAgo, int total, int passed, int failed = -1, int notApplicable = 0,
        int definition = 7, string project = "Platform") => new()
        {
            ProfileId = profile,
            Collection = "DefaultCollection",
            RunId = ++_nextRun,
            Project = project,
            DefinitionId = definition,
            PipelineName = $"{project} Pipeline {definition}",
            BuildId = 5000 + _nextRun,
            State = "Completed",
            Total = total,
            Passed = passed,
            Failed = failed < 0 ? total - passed - notApplicable : failed,
            NotApplicable = notApplicable,
            CompletedDate = _now.AddDays(-daysAgo),
            DurationSeconds = 60,
        };

    private static FlakyTest Flaky(Guid profile, int window, string test, int passed, int failed, string pipeline = "Platform Pipeline 7", string project = "Platform") => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        Project = project,
        WindowDays = window,
        PipelineName = pipeline,
        TestName = test,
        ContainerName = "Platform.Tests.dll",
        Passed = passed,
        Failed = failed,
        FlakyMarked = 0,
        ComputedAt = _now.AddMinutes(-5),
    };

    private async Task<JsonElement> GetAsync(string url)
    {
        using var client = Viewer();
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;
    }

    [Fact]
    public async Task The_last_7_days_by_default_with_the_pass_rate_left_out_not_applicable_tests()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Scan(profile), Run(profile, 1, total: 40, passed: 36, notApplicable: 4), Run(profile, 2, total: 20, passed: 10), Run(profile, 10, total: 50, passed: 0));

        var body = await GetAsync($"/api/insights/tests?connectionId={profile}");

        Assert.Equal("7d", body.GetProperty("window").GetString());
        var summary = body.GetProperty("summary");
        Assert.Equal((2, 60, 46, 10, 4), (summary.GetProperty("runs").GetInt32(), summary.GetProperty("total").GetInt32(),
            summary.GetProperty("passed").GetInt32(), summary.GetProperty("failed").GetInt32(), summary.GetProperty("notApplicable").GetInt32()));
        // Passed out of total minus not applicable: 46 / 56.
        Assert.Equal(46d / 56, summary.GetProperty("passRate").GetDouble(), 6);
        Assert.Equal(_now.AddMinutes(-1), Assert.Single(body.GetProperty("freshness").EnumerateArray()).GetProperty("asOf").GetDateTimeOffset());
    }

    [Fact]
    public async Task The_30_day_window_reaches_further_back_and_the_trend_has_one_point_per_day()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Scan(profile), Run(profile, 0.2, total: 10, passed: 10), Run(profile, 10, total: 10, passed: 5), Run(profile, 40, total: 10, passed: 0));

        var body = await GetAsync($"/api/insights/tests?connectionId={profile}&window=30d");

        Assert.Equal(2, body.GetProperty("summary").GetProperty("runs").GetInt32());
        var trend = body.GetProperty("trend").EnumerateArray().ToList();
        Assert.Equal(30, trend.Count);
        Assert.Equal("2026-10-21", trend[0].GetProperty("date").GetString());
        Assert.Equal("2026-11-19", trend[^1].GetProperty("date").GetString());
        Assert.Equal(1d, trend[^1].GetProperty("passRate").GetDouble());
        var tenDaysAgo = trend.Single(point => point.GetProperty("date").GetString() == "2026-11-09");
        Assert.Equal((1, 0.5), (tenDaysAgo.GetProperty("runs").GetInt32(), tenDaysAgo.GetProperty("passRate").GetDouble()));
        Assert.Equal(JsonValueKind.Null, trend[1].GetProperty("passRate").ValueKind);
    }

    [Fact]
    public async Task Pipelines_come_worst_first_with_their_runs_and_rates()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile),
            Run(profile, 1, total: 10, passed: 10, definition: 7), Run(profile, 2, total: 10, passed: 8, definition: 7),
            Run(profile, 1, total: 10, passed: 5, definition: 8));

        var pipelines = (await GetAsync($"/api/insights/tests?connectionId={profile}")).GetProperty("pipelines").EnumerateArray().ToList();

        Assert.Equal(
            [(8, "Platform Pipeline 8", 1, 0.5), (7, "Platform Pipeline 7", 2, 0.9)],
            pipelines.Select(p => (p.GetProperty("definitionId").GetInt32(), p.GetProperty("pipelineName").GetString(),
                p.GetProperty("runs").GetInt32(), Math.Round(p.GetProperty("passRate").GetDouble(), 6))));
    }

    [Fact]
    public async Task Flaky_tests_of_the_window_come_most_failing_first_with_their_flakiness()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile),
            Flaky(profile, 7, "Orders_Retry_Flaky007", passed: 7, failed: 3), Flaky(profile, 7, "Users_Sync_Flaky012", passed: 2, failed: 6),
            Flaky(profile, 30, "Cache_Read_Flaky020", passed: 20, failed: 4));

        var week = (await GetAsync($"/api/insights/tests?connectionId={profile}")).GetProperty("flaky");
        var month = (await GetAsync($"/api/insights/tests?connectionId={profile}&window=30d")).GetProperty("flaky");

        Assert.True(week.GetProperty("available").GetBoolean());
        Assert.Equal(
            [("Users_Sync_Flaky012", 6, 0.75), ("Orders_Retry_Flaky007", 3, 0.3)],
            week.GetProperty("tests").EnumerateArray().Select(t => (t.GetProperty("testName").GetString(), t.GetProperty("failed").GetInt32(), t.GetProperty("flakiness").GetDouble())));
        var first = week.GetProperty("tests")[0];
        Assert.Equal(("Platform", "Platform Pipeline 7", "Platform.Tests.dll", 2), (first.GetProperty("project").GetString(),
            first.GetProperty("pipelineName").GetString(), first.GetProperty("containerName").GetString(), first.GetProperty("passed").GetInt32()));
        Assert.Equal(["Cache_Read_Flaky020"], month.GetProperty("tests").EnumerateArray().Select(t => t.GetProperty("testName").GetString()));
    }

    [Fact]
    public async Task Without_analytics_the_flaky_list_says_it_needs_analytics()
    {
        var profile = await ProfileAsync(analytics: false);
        // A snapshot from before Analytics went away is not shown.
        await StoreAsync(Scan(profile), Run(profile, 1, total: 10, passed: 9), Flaky(profile, 7, "Old_Flaky", 1, 1));

        var flaky = (await GetAsync($"/api/insights/tests?connectionId={profile}")).GetProperty("flaky");

        Assert.False(flaky.GetProperty("available").GetBoolean());
        Assert.Empty(flaky.GetProperty("tests").EnumerateArray());
    }

    [Fact]
    public async Task Filters_narrow_runs_and_flaky_tests_and_the_lists_offer_every_choice()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile), Scan(profile, "Payments"),
            Run(profile, 1, total: 10, passed: 10, definition: 7), Run(profile, 1, total: 10, passed: 0, definition: 8),
            Run(profile, 1, total: 10, passed: 5, definition: 9, project: "Payments"),
            Flaky(profile, 7, "A_Flaky", 1, 1), Flaky(profile, 7, "B_Flaky", 1, 1, pipeline: "Platform Pipeline 8"),
            Flaky(profile, 7, "C_Flaky", 1, 1, pipeline: "Payments Pipeline 9", project: "Payments"));

        var byProject = await GetAsync($"/api/insights/tests?connectionId={profile}&project=payments");
        var byPipeline = await GetAsync($"/api/insights/tests?connectionId={profile}&definition=8");

        Assert.Equal(1, byProject.GetProperty("summary").GetProperty("runs").GetInt32());
        Assert.Equal(["C_Flaky"], byProject.GetProperty("flaky").GetProperty("tests").EnumerateArray().Select(t => t.GetProperty("testName").GetString()));
        Assert.Equal(0d, byPipeline.GetProperty("summary").GetProperty("passRate").GetDouble());
        Assert.Equal(["B_Flaky"], byPipeline.GetProperty("flaky").GetProperty("tests").EnumerateArray().Select(t => t.GetProperty("testName").GetString()));
        Assert.Equal(["Payments", "Platform"], byPipeline.GetProperty("projects").EnumerateArray().Select(p => p.GetString()));
        Assert.Equal(
            [("Payments", 9), ("Platform", 7), ("Platform", 8)],
            byPipeline.GetProperty("pipelineChoices").EnumerateArray().Select(p => (p.GetProperty("project").GetString(), p.GetProperty("definitionId").GetInt32())));
    }

    [Fact]
    public async Task A_connection_never_collected_has_no_runs_no_rate_and_no_as_of()
    {
        var profile = await ProfileAsync();

        var body = await GetAsync($"/api/insights/tests?connectionId={profile}");

        Assert.Equal(0, body.GetProperty("summary").GetProperty("runs").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("summary").GetProperty("passRate").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("freshness")[0].GetProperty("asOf").ValueKind);
        Assert.Empty(body.GetProperty("pipelines").EnumerateArray());
    }

    [Theory]
    [InlineData("window=24h", "window")]
    [InlineData("definition=x", "definition")]
    [InlineData("collection=Nope", "collection")]
    public async Task Bad_input_is_a_field_error(string query, string field)
    {
        var profile = await ProfileAsync();
        using var client = Viewer();

        using var response = await client.GetAsync($"/api/insights/tests?connectionId={profile}&{query}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains($"\"{field}\"", await TestApi.BodyAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_connection_is_404_anonymous_is_refused_and_viewers_get_an_etag()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();

        using var unknown = await viewer.GetAsync($"/api/insights/tests?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);
        using var read = await viewer.GetAsync($"/api/insights/tests?connectionId={profile}", TestContext.Current.CancellationToken);
        using var refused = await anonymous.GetAsync($"/api/insights/tests?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
