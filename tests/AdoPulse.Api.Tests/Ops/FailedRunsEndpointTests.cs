using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Ops;

/// <summary>F-033 criterion 2: GET /api/ops/runs/failed.</summary>
[Trait("Category", "Integration")]
public sealed class FailedRunsEndpointTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));

    private int _nextBuild = 100;

    public void Dispose() => _api.Dispose();

    private HttpClient Viewer() => _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

    private async Task<Guid> ProfileAsync(string baseUrl = "https://ado.example.local/tfs", params string[] collections)
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, new
        {
            name = $"ADO {new Uri(baseUrl).Host}",
            kind = "Server",
            baseUrl,
            collections = collections.Length == 0 ? ["DefaultCollection"] : collections,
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

    private static BuildsCapture Capture(Guid profile) =>
        new() { ProfileId = profile, Collection = "DefaultCollection", CapturedAt = _now.AddMinutes(-1), Running = 0 };

    private CompletedBuild Build(
        Guid profile, double hoursAgo, string result = "failed", int definitionId = 7, string project = "Platform",
        string? task = "Test", string? details = CompletedBuild.DetailsRead, int? buildId = null) => new()
        {
            ProfileId = profile,
            Collection = "DefaultCollection",
            ProjectName = project,
            BuildId = buildId ?? ++_nextBuild,
            DefinitionId = definitionId,
            DefinitionName = $"Pipeline {definitionId}",
            BuildNumber = $"20261118.{buildId ?? _nextBuild}",
            QueueTime = _now.AddHours(-hoursAgo).AddMinutes(-12),
            StartTime = _now.AddHours(-hoursAgo).AddMinutes(-10),
            FinishTime = _now.AddHours(-hoursAgo),
            Result = result,
            FailureDetails = result == "failed" ? details : null,
            FailedStage = result == "failed" && details == CompletedBuild.DetailsRead ? "Verify" : null,
            FailedJob = result == "failed" && details == CompletedBuild.DetailsRead ? "Linux" : null,
            FailedTask = result == "failed" && details == CompletedBuild.DetailsRead ? task : null,
            FailureMessage = result == "failed" && details == CompletedBuild.DetailsRead ? $"{task} failed." : null,
        };

    private async Task<JsonElement> GetAsync(string url)
    {
        using var client = Viewer();
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;
    }

    private static List<int> BuildIds(JsonElement body) =>
        [.. body.GetProperty("runs").EnumerateArray().Select(run => run.GetProperty("buildId").GetInt32())];

    [Fact]
    public async Task The_last_24_hours_by_default_with_summary_rate_and_runs_newest_first()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Capture(profile),
            Build(profile, 1, buildId: 1), Build(profile, 3, buildId: 2, task: "Build"),
            Build(profile, 2, "succeeded"), Build(profile, 2, "succeeded"),
            Build(profile, 2, "canceled"), Build(profile, 2, "partiallySucceeded"),
            Build(profile, 30, buildId: 3));

        var body = await GetAsync($"/api/ops/runs/failed?connectionId={profile}");

        Assert.Equal("24h", body.GetProperty("window").GetString());
        var summary = body.GetProperty("summary");
        // Failed out of every completed run in the window; canceled and partially succeeded are not failures.
        Assert.Equal((2, 6), (summary.GetProperty("failed").GetInt32(), summary.GetProperty("completed").GetInt32()));
        Assert.Equal(2d / 6, summary.GetProperty("failureRate").GetDouble(), 6);
        Assert.Equal([1, 2], BuildIds(body));
        var run = body.GetProperty("runs")[0];
        Assert.Equal(("Platform", 7, "Pipeline 7", "20261118.1", 600d),
            (run.GetProperty("project").GetString(), run.GetProperty("definitionId").GetInt32(), run.GetProperty("pipelineName").GetString(),
             run.GetProperty("buildNumber").GetString(), run.GetProperty("durationSeconds").GetDouble()));
        Assert.Equal(_now.AddHours(-1), run.GetProperty("finishTime").GetDateTimeOffset());
        Assert.Equal(("read", "Verify", "Linux", "Test", "Test failed."),
            (run.GetProperty("details").GetString(), run.GetProperty("failedStage").GetString(), run.GetProperty("failedJob").GetString(),
             run.GetProperty("failedTask").GetString(), run.GetProperty("message").GetString()));
        Assert.Equal("https://ado.example.local/tfs/DefaultCollection/Platform/_build/results?buildId=1", run.GetProperty("url").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("nextCursor").ValueKind);
        Assert.Equal(_now.AddMinutes(-1), Assert.Single(body.GetProperty("freshness").EnumerateArray()).GetProperty("asOf").GetDateTimeOffset());
    }

    [Fact]
    public async Task The_7_day_window_reaches_further_back()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Capture(profile), Build(profile, 1, buildId: 1), Build(profile, 30, buildId: 2), Build(profile, 24 * 8, buildId: 3));

        var body = await GetAsync($"/api/ops/runs/failed?connectionId={profile}&window=7d");

        Assert.Equal("7d", body.GetProperty("window").GetString());
        Assert.Equal([1, 2], BuildIds(body));
    }

    [Fact]
    public async Task The_most_failing_pipelines_and_tasks_come_first_with_each_pipelines_own_rate()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Capture(profile),
            Build(profile, 1, definitionId: 8, task: "Build"), Build(profile, 2, definitionId: 8, task: "Build"),
            Build(profile, 3, definitionId: 8, task: "Test"), Build(profile, 4, "succeeded", definitionId: 8),
            Build(profile, 1, definitionId: 7, task: "Build"), Build(profile, 5, definitionId: 7, details: CompletedBuild.DetailsUnavailable),
            Build(profile, 2, "succeeded", definitionId: 7), Build(profile, 2, "succeeded", definitionId: 7), Build(profile, 2, "succeeded", definitionId: 7));

        var summary = (await GetAsync($"/api/ops/runs/failed?connectionId={profile}")).GetProperty("summary");

        Assert.Equal(
            [(8, "Pipeline 8", 3, 4), (7, "Pipeline 7", 2, 5)],
            summary.GetProperty("topPipelines").EnumerateArray().Select(p =>
                (p.GetProperty("definitionId").GetInt32(), p.GetProperty("pipelineName").GetString(), p.GetProperty("failed").GetInt32(), p.GetProperty("completed").GetInt32())));
        // Only failures whose task is known count toward a task.
        Assert.Equal(
            [("Build", 3), ("Test", 1)],
            summary.GetProperty("topTasks").EnumerateArray().Select(t => (t.GetProperty("task").GetString(), t.GetProperty("failed").GetInt32())));
    }

    [Fact]
    public async Task The_most_failing_lists_hold_five_each()
    {
        var profile = await ProfileAsync();
        await StoreAsync([Capture(profile), .. Enumerable.Range(1, 7).Select(n => Build(profile, n, definitionId: n, task: $"Task {n}"))]);

        var summary = (await GetAsync($"/api/ops/runs/failed?connectionId={profile}")).GetProperty("summary");

        Assert.Equal(5, summary.GetProperty("topPipelines").GetArrayLength());
        Assert.Equal(5, summary.GetProperty("topTasks").GetArrayLength());
        Assert.Equal(7, summary.GetProperty("failed").GetInt32());
    }

    [Fact]
    public async Task Filters_narrow_by_project_and_pipeline_and_the_lists_offer_every_choice()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Capture(profile),
            Build(profile, 1, buildId: 1), Build(profile, 2, buildId: 2, definitionId: 8),
            Build(profile, 3, buildId: 3, project: "Payments", definitionId: 9), Build(profile, 4, "succeeded", project: "Payments", definitionId: 9));

        var byProject = await GetAsync($"/api/ops/runs/failed?connectionId={profile}&project=payments");
        var byPipeline = await GetAsync($"/api/ops/runs/failed?connectionId={profile}&definition=8");

        Assert.Equal([3], BuildIds(byProject));
        Assert.Equal((1, 2), (byProject.GetProperty("summary").GetProperty("failed").GetInt32(), byProject.GetProperty("summary").GetProperty("completed").GetInt32()));
        Assert.Equal([2], BuildIds(byPipeline));
        Assert.Equal(["Payments", "Platform"], byPipeline.GetProperty("projects").EnumerateArray().Select(p => p.GetString()));
        Assert.Equal(
            [("Payments", 9, "Pipeline 9"), ("Platform", 7, "Pipeline 7"), ("Platform", 8, "Pipeline 8")],
            byPipeline.GetProperty("pipelines").EnumerateArray().Select(p =>
                (p.GetProperty("project").GetString(), p.GetProperty("definitionId").GetInt32(), p.GetProperty("pipelineName").GetString())));
    }

    [Fact]
    public async Task Runs_come_in_pages_with_a_cursor_to_the_next()
    {
        var profile = await ProfileAsync();
        await StoreAsync([Capture(profile), .. Enumerable.Range(1, 5).Select(n => Build(profile, n, buildId: n))]);

        var first = await GetAsync($"/api/ops/runs/failed?connectionId={profile}&top=2");
        var second = await GetAsync($"/api/ops/runs/failed?connectionId={profile}&top=2&cursor={first.GetProperty("nextCursor").GetString()}");
        var third = await GetAsync($"/api/ops/runs/failed?connectionId={profile}&top=2&cursor={second.GetProperty("nextCursor").GetString()}");

        Assert.Equal([1, 2], BuildIds(first));
        Assert.Equal([3, 4], BuildIds(second));
        Assert.Equal([5], BuildIds(third));
        Assert.Equal(JsonValueKind.Null, third.GetProperty("nextCursor").ValueKind);
        // The summary covers the whole window on every page.
        Assert.Equal(5, second.GetProperty("summary").GetProperty("failed").GetInt32());
    }

    [Fact]
    public async Task Runs_whose_details_are_not_read_yet_or_not_available_say_so()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Capture(profile), Build(profile, 1, buildId: 1, details: null), Build(profile, 2, buildId: 2, details: CompletedBuild.DetailsUnavailable));

        var runs = (await GetAsync($"/api/ops/runs/failed?connectionId={profile}")).GetProperty("runs");

        Assert.Equal(["pending", "unavailable"], runs.EnumerateArray().Select(run => run.GetProperty("details").GetString()));
        Assert.All(runs.EnumerateArray(), run => Assert.Equal(JsonValueKind.Null, run.GetProperty("failedTask").ValueKind));
    }

    [Fact]
    public async Task A_connection_never_collected_has_no_runs_no_rate_and_no_as_of()
    {
        var profile = await ProfileAsync();

        var body = await GetAsync($"/api/ops/runs/failed?connectionId={profile}");

        Assert.Empty(body.GetProperty("runs").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("summary").GetProperty("failureRate").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("freshness")[0].GetProperty("asOf").ValueKind);
    }

    [Theory]
    [InlineData("window=30d", "window")]
    [InlineData("top=0", "top")]
    [InlineData("top=201", "top")]
    [InlineData("cursor=not-a-cursor", "cursor")]
    [InlineData("definition=abc", "definition")]
    public async Task Bad_input_is_a_field_error(string query, string field)
    {
        var profile = await ProfileAsync();
        using var client = Viewer();

        using var response = await client.GetAsync($"/api/ops/runs/failed?connectionId={profile}&{query}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains($"\"{field}\"", await TestApi.BodyAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_connection_is_404_and_anonymous_requests_are_refused_and_viewers_get_an_etag()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();

        using var unknown = await viewer.GetAsync($"/api/ops/runs/failed?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);
        using var read = await viewer.GetAsync($"/api/ops/runs/failed?connectionId={profile}", TestContext.Current.CancellationToken);
        using var refused = await anonymous.GetAsync($"/api/ops/runs/failed?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
