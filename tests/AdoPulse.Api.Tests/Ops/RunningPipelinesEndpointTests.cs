using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Ops;

/// <summary>F-032 criterion 2: GET /api/ops/runs/running.</summary>
[Trait("Category", "Integration")]
public sealed class RunningPipelinesEndpointTests : IDisposable
{
    private static readonly DateTimeOffset _earlier = new(2026, 11, 18, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _latest = _earlier.AddMinutes(1);

    private readonly TestApi _api = new();

    public void Dispose() => _api.Dispose();

    private HttpClient Viewer() => _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

    private async Task<Guid> ProfileAsync(string baseUrl = "https://ado.example.local/tfs", params string[] collections)
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, new
        {
            // Connection names are unique: name each after its base URL.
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

    private static BuildsCapture Capture(Guid profile, DateTimeOffset at, int running = 1, string collection = "DefaultCollection") =>
        new() { ProfileId = profile, Collection = collection, CapturedAt = at, Running = running };

    private static RunningBuild Running(
        Guid profile, DateTimeOffset at, int buildId, int startedMinutesBefore, int definitionId = 7, string project = "Platform",
        string collection = "DefaultCollection", params RunningStage[] stages) => new()
        {
            ProfileId = profile,
            Collection = collection,
            ProjectName = project,
            BuildId = buildId,
            DefinitionId = definitionId,
            DefinitionName = $"Pipeline {definitionId}",
            BuildNumber = $"20261118.{buildId}",
            StartTime = at.AddMinutes(-startedMinutesBefore),
            CapturedAt = at,
            Stages = [.. stages],
        };

    private static int _nextBuild = 1000;

    private static CompletedBuild Completed(Guid profile, int definitionId, int minutes, string result = "succeeded", int finishedHoursAgo = 1) => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        ProjectName = "Platform",
        BuildId = Interlocked.Increment(ref _nextBuild),
        DefinitionId = definitionId,
        DefinitionName = $"Pipeline {definitionId}",
        BuildNumber = "x",
        StartTime = _earlier.AddHours(-finishedHoursAgo).AddMinutes(-minutes),
        FinishTime = _earlier.AddHours(-finishedHoursAgo),
        Result = result,
    };

    private async Task<JsonElement> GetAsync(string url)
    {
        using var client = Viewer();
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;
    }

    private static List<JsonElement> Runs(JsonElement body) => [.. body.GetProperty("runs").EnumerateArray()];

    [Fact]
    public async Task Running_builds_come_from_the_latest_capture_longest_running_first_with_their_stages()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Capture(profile, _earlier), Running(profile, _earlier, 1, 50),
            Capture(profile, _latest, running: 2),
            Running(profile, _latest, 2, 5),
            Running(profile, _latest, 3, 30, stages:
            [
                new RunningStage { Name = "Build", Order = 1, State = "completed", Result = "succeeded" },
                new RunningStage { Name = "Deploy", Order = 2, State = "inProgress" },
            ]));

        var body = await GetAsync($"/api/ops/runs/running?connectionId={profile}");
        var runs = Runs(body);

        Assert.Equal([3, 2], runs.Select(run => run.GetProperty("buildId").GetInt32()));
        var three = runs[0];
        Assert.Equal(("Platform", "Pipeline 7", "20261118.3", 1800d),
            (three.GetProperty("project").GetString(), three.GetProperty("pipelineName").GetString(),
             three.GetProperty("buildNumber").GetString(), three.GetProperty("elapsedSeconds").GetDouble()));
        Assert.Equal(_latest.AddMinutes(-30), three.GetProperty("startTime").GetDateTimeOffset());
        Assert.Equal(
            [("Build", "completed", "succeeded"), ("Deploy", "inProgress", null)],
            three.GetProperty("stages").EnumerateArray().Select(stage =>
                (stage.GetProperty("name").GetString(), stage.GetProperty("state").GetString(), stage.GetProperty("result").GetString())));
        var freshness = Assert.Single(body.GetProperty("freshness").EnumerateArray());
        Assert.Equal(_latest, freshness.GetProperty("asOf").GetDateTimeOffset());
    }

    [Fact]
    public async Task Collected_with_nothing_running_differs_from_never_collected()
    {
        var never = await ProfileAsync();
        var quiet = await ProfileAsync("https://quiet.example.local/tfs");
        await StoreAsync(Capture(quiet, _latest, running: 0));

        var neverBody = await GetAsync($"/api/ops/runs/running?connectionId={never}");
        var quietBody = await GetAsync($"/api/ops/runs/running?connectionId={quiet}");

        Assert.Empty(Runs(neverBody));
        Assert.Equal(JsonValueKind.Null, neverBody.GetProperty("freshness")[0].GetProperty("asOf").ValueKind);
        Assert.Empty(Runs(quietBody));
        Assert.Equal(_latest, quietBody.GetProperty("freshness")[0].GetProperty("asOf").GetDateTimeOffset());
    }

    [Theory]
    [InlineData(new[] { 10, 30, 20 }, 1200d)]
    [InlineData(new[] { 10, 40, 20, 30 }, 1500d)]
    public async Task The_typical_duration_is_the_median_of_the_pipelines_succeeded_builds(int[] minutes, double typical)
    {
        var profile = await ProfileAsync();
        await StoreAsync([Capture(profile, _latest), Running(profile, _latest, 1, 5), .. minutes.Select(m => (object)Completed(profile, 7, m))]);

        var run = Runs(await GetAsync($"/api/ops/runs/running?connectionId={profile}")).Single();

        Assert.Equal(typical, run.GetProperty("typicalSeconds").GetDouble());
    }

    [Fact]
    public async Task Only_the_last_20_succeeded_builds_of_the_same_pipeline_count()
    {
        var profile = await ProfileAsync();
        var rows = new List<object> { Capture(profile, _latest), Running(profile, _latest, 1, 5) };
        // 20 recent 10-minute runs, older 100-minute runs, failed and other-pipeline runs: only the 20 count.
        rows.AddRange(Enumerable.Range(0, 20).Select(_ => Completed(profile, 7, 10, finishedHoursAgo: 1)));
        // More older runs than recent ones: counting them would move the median to 100 minutes.
        rows.AddRange(Enumerable.Range(0, 25).Select(_ => Completed(profile, 7, 100, finishedHoursAgo: 48)));
        rows.Add(Completed(profile, 7, 500, result: "failed"));
        rows.Add(Completed(profile, 8, 700));
        await StoreAsync([.. rows]);

        var run = Runs(await GetAsync($"/api/ops/runs/running?connectionId={profile}")).Single();

        Assert.Equal(600d, run.GetProperty("typicalSeconds").GetDouble());
    }

    [Fact]
    public async Task Failed_and_canceled_runs_never_count_toward_the_typical_duration()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Capture(profile, _latest), Running(profile, _latest, 1, 5),
            Completed(profile, 7, 10, finishedHoursAgo: 5), Completed(profile, 7, 10, finishedHoursAgo: 5), Completed(profile, 7, 10, finishedHoursAgo: 5),
            // The most recent runs: long, and not succeeded. Counting them would make the median 255 minutes.
            Completed(profile, 7, 500, result: "failed"), Completed(profile, 7, 500, result: "failed"), Completed(profile, 7, 500, result: "canceled"));

        var run = Runs(await GetAsync($"/api/ops/runs/running?connectionId={profile}")).Single();

        Assert.Equal(600d, run.GetProperty("typicalSeconds").GetDouble());
    }

    [Fact]
    public async Task With_fewer_than_3_succeeded_builds_there_is_no_typical_duration_and_never_stuck()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Capture(profile, _latest), Running(profile, _latest, 1, 500), Completed(profile, 7, 10), Completed(profile, 7, 10));

        var run = Runs(await GetAsync($"/api/ops/runs/running?connectionId={profile}")).Single();

        Assert.Equal(JsonValueKind.Null, run.GetProperty("typicalSeconds").ValueKind);
        Assert.False(run.GetProperty("stuck").GetBoolean());
    }

    [Theory]
    [InlineData(20, false)]
    [InlineData(21, true)]
    public async Task A_run_is_stuck_past_twice_its_typical_duration(int elapsedMinutes, bool stuck)
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Capture(profile, _latest), Running(profile, _latest, 1, elapsedMinutes),
            Completed(profile, 7, 10), Completed(profile, 7, 10), Completed(profile, 7, 10));

        var run = Runs(await GetAsync($"/api/ops/runs/running?connectionId={profile}")).Single();

        Assert.Equal(stuck, run.GetProperty("stuck").GetBoolean());
    }

    [Fact]
    public async Task The_link_to_the_run_is_built_from_the_base_url_collection_and_project()
    {
        var profile = await ProfileAsync("https://ado.example.local/tfs/", "Default Collection");
        await StoreAsync(
            Capture(profile, _latest, collection: "Default Collection"),
            Running(profile, _latest, 42, 5, project: "Payments & Billing", collection: "Default Collection"));

        var run = Runs(await GetAsync($"/api/ops/runs/running?connectionId={profile}")).Single();

        Assert.Equal(
            "https://ado.example.local/tfs/Default%20Collection/Payments%20%26%20Billing/_build/results?buildId=42",
            run.GetProperty("url").GetString());
    }

    [Fact]
    public async Task The_project_filter_narrows_the_runs_and_the_project_list_offers_every_project()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Capture(profile, _latest, running: 2),
            Running(profile, _latest, 1, 5, project: "Platform"),
            Running(profile, _latest, 2, 5, project: "Payments"),
            Completed(profile, 7, 10));

        var all = await GetAsync($"/api/ops/runs/running?connectionId={profile}");
        var payments = await GetAsync($"/api/ops/runs/running?connectionId={profile}&project=payments");

        Assert.Equal(["Payments", "Platform"], all.GetProperty("projects").EnumerateArray().Select(p => p.GetString()));
        Assert.Equal([2], Runs(payments).Select(run => run.GetProperty("buildId").GetInt32()));
        Assert.Equal(["Payments", "Platform"], payments.GetProperty("projects").EnumerateArray().Select(p => p.GetString()));
    }

    [Fact]
    public async Task Bad_input_is_a_field_error_and_an_unknown_connection_is_404()
    {
        var profile = await ProfileAsync();
        using var client = Viewer();

        using var missing = await client.GetAsync("/api/ops/runs/running", TestContext.Current.CancellationToken);
        using var unknownCollection = await client.GetAsync($"/api/ops/runs/running?connectionId={profile}&collection=Nope", TestContext.Current.CancellationToken);
        using var unknown = await client.GetAsync($"/api/ops/runs/running?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknownCollection.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Viewers_may_read_with_an_etag_and_anonymous_requests_are_refused()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();

        using var read = await viewer.GetAsync($"/api/ops/runs/running?connectionId={profile}", TestContext.Current.CancellationToken);
        using var refused = await anonymous.GetAsync($"/api/ops/runs/running?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
