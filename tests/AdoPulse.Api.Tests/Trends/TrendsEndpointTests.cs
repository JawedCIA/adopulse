using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Trends;

/// <summary>F-060 criteria 1 to 3: deployment pipelines, DORA metrics, and weekly trends.</summary>
[Trait("Category", "Integration")]
public sealed class TrendsEndpointTests : IDisposable
{
    // A Sunday: the week of now started on Monday 2026-11-16.
    private static readonly DateTimeOffset _now = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] _collections = ["DefaultCollection"];

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));
    private int _nextBuild;
    private int _nextPullRequest;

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

    private CompletedBuild Run(Guid profile, int definition, double daysAgo, string result, double minutes = 10, string project = "Platform") => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        ProjectName = project,
        BuildId = ++_nextBuild,
        DefinitionId = definition,
        DefinitionName = definition == 7 ? "Deploy" : $"Pipeline {definition}",
        BuildNumber = $"b{_nextBuild}",
        QueueTime = _now.AddDays(-daysAgo).AddMinutes(-minutes - 1),
        StartTime = _now.AddDays(-daysAgo).AddMinutes(-minutes),
        FinishTime = _now.AddDays(-daysAgo),
        Result = result,
    };

    private PullRequestRecord PullRequest(Guid profile, double createdDaysAgo, double? closedDaysAgo, string status = "completed") => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        PullRequestId = ++_nextPullRequest,
        Project = "Platform",
        Repository = "Platform",
        TargetBranch = "refs/heads/main",
        Status = status,
        Title = "Change",
        MergeStatus = "succeeded",
        CreatedDate = _now.AddDays(-createdDaysAgo),
        ClosedDate = closedDaysAgo is { } closed ? _now.AddDays(-closed) : null,
        SeenAt = _now,
    };

    private static DeploymentPipeline Marked(Guid profile, int definition, string project = "Platform") => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        Project = project,
        DefinitionId = definition,
        DefinitionName = "Deploy",
    };

    private static async Task<JsonElement> GetAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        var text = await TestApi.BodyAsync(response);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private static double? Number(JsonElement element, string name) =>
        element.GetProperty(name).ValueKind == JsonValueKind.Null ? null : element.GetProperty(name).GetDouble();

    [Fact]
    public async Task Admins_list_every_pipeline_seen_in_builds_and_mark_deployments_with_an_audit_entry()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Run(profile, 7, 3, "succeeded"), Run(profile, 7, 2, "failed"), Run(profile, 8, 1, "succeeded"));
        using var admin = _api.AdminClient();

        var before = await GetAsync(admin, $"/api/admin/trends/deployment-pipelines?connectionId={profile}");
        Assert.Equal([("Deploy", false), ("Pipeline 8", false)],
            before.GetProperty("pipelines").EnumerateArray().Select(p => (p.GetProperty("name").GetString(), p.GetProperty("marked").GetBoolean())));
        using var saved = await admin.PutAsJsonAsync($"/api/admin/trends/deployment-pipelines?connectionId={profile}", new
        {
            version = before.GetProperty("version").GetString(),
            pipelines = new[] { new { collection = "DefaultCollection", project = "Platform", definitionId = 7 } },
        }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var after = await GetAsync(admin, $"/api/admin/trends/deployment-pipelines?connectionId={profile}");

        Assert.Equal([("Deploy", true), ("Pipeline 8", false)],
            after.GetProperty("pipelines").EnumerateArray().Select(p => (p.GetProperty("name").GetString(), p.GetProperty("marked").GetBoolean())));
        Assert.NotEqual(before.GetProperty("version").GetString(), after.GetProperty("version").GetString());
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var audit = await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().AuditEntries
            .SingleAsync(entry => entry.Action == "deploymentPipelines.update", TestContext.Current.CancellationToken);
        Assert.Equal(profile.ToString(), audit.TargetId);
        Assert.Contains("Platform/Deploy", audit.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_save_from_an_old_list_is_refused_and_an_unknown_pipeline_is_a_field_error()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Run(profile, 7, 3, "succeeded"));
        using var admin = _api.AdminClient();
        var version = (await GetAsync(admin, $"/api/admin/trends/deployment-pipelines?connectionId={profile}")).GetProperty("version").GetString();
        var mark = new[] { new { collection = "DefaultCollection", project = "Platform", definitionId = 7 } };
        using var first = await admin.PutAsJsonAsync($"/api/admin/trends/deployment-pipelines?connectionId={profile}", new { version, pipelines = mark },
            TestContext.Current.CancellationToken);

        using var stale = await admin.PutAsJsonAsync($"/api/admin/trends/deployment-pipelines?connectionId={profile}", new { version, pipelines = mark },
            TestContext.Current.CancellationToken);
        var current = (await GetAsync(admin, $"/api/admin/trends/deployment-pipelines?connectionId={profile}")).GetProperty("version").GetString();
        using var unknown = await admin.PutAsJsonAsync($"/api/admin/trends/deployment-pipelines?connectionId={profile}", new
        {
            version = current,
            pipelines = new[] { new { collection = "DefaultCollection", project = "Platform", definitionId = 99 } },
        }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Contains("\"pipelines\"", await TestApi.BodyAsync(unknown), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_admins_mark_pipelines()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();

        using var list = await viewer.GetAsync($"/api/admin/trends/deployment-pipelines?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
    }

    [Fact]
    public async Task Dora_counts_deployments_failures_restores_and_pull_request_cycle_time_against_the_previous_window()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Marked(profile, 7),
            // This window (30 days): fail then succeed 2 h later; succeed; partial then succeed a day later; canceled; failed, still failing.
            Run(profile, 7, 20.5, "failed"), Run(profile, 7, 20.5 - (2.0 / 24), "succeeded"),
            Run(profile, 7, 10, "succeeded"),
            Run(profile, 7, 5, "partiallySucceeded"), Run(profile, 7, 4, "succeeded"),
            Run(profile, 7, 2, "canceled"),
            Run(profile, 7, 1, "failed"),
            // Not a deployment pipeline.
            Run(profile, 8, 3, "failed"),
            // The previous window: one deployment.
            Run(profile, 7, 40, "succeeded"),
            PullRequest(profile, 3, 1), PullRequest(profile, 6, 5), PullRequest(profile, 4, 2, status: "abandoned"), PullRequest(profile, 2, null, status: "active"));
        using var viewer = Viewer();

        var body = await GetAsync(viewer, $"/api/insights/dora?connectionId={profile}");

        Assert.Equal(("30d", "ready"), (body.GetProperty("window").GetString(), body.GetProperty("status").GetString()));
        var current = body.GetProperty("current");
        // Three successful deployments in 30 days.
        Assert.Equal(3 / (30.0 / 7), Number(current, "deploymentsPerWeek")!.Value, 6);
        Assert.Equal((3, 6, 0.5), (current.GetProperty("deployments").GetInt32(), current.GetProperty("finishedRuns").GetInt32(), Number(current, "changeFailureRate")!.Value));
        // Restores after 2 h and 24 h: the median is 13 h; one still failing.
        Assert.Equal(13, Number(current, "timeToRestoreHours")!.Value, 6);
        Assert.Equal(1, current.GetProperty("notRestored").GetInt32());
        // Completed pull requests took 48 h and 24 h.
        Assert.Equal(36, Number(current, "pullRequestCycleTimeHours")!.Value, 6);
        var previous = body.GetProperty("previous");
        Assert.Equal((1, 0.0), (previous.GetProperty("deployments").GetInt32(), Number(previous, "changeFailureRate")!.Value));
        Assert.Null(Number(previous, "timeToRestoreHours"));
        Assert.Null(Number(previous, "pullRequestCycleTimeHours"));
        Assert.Equal(["Deploy"], body.GetProperty("pipelines").EnumerateArray().Select(p => p.GetString()));
    }

    [Fact]
    public async Task A_streak_of_failures_is_restored_from_its_first_failure()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Marked(profile, 7), Run(profile, 7, 3, "failed"), Run(profile, 7, 2, "failed"), Run(profile, 7, 1, "succeeded"));
        using var viewer = Viewer();

        var current = (await GetAsync(viewer, $"/api/insights/dora?connectionId={profile}")).GetProperty("current");

        // Broken from 3 days ago until a day ago: 48 hours, one restore, not two.
        Assert.Equal(48, Number(current, "timeToRestoreHours")!.Value, 6);
        Assert.Equal(0, current.GetProperty("notRestored").GetInt32());
    }

    [Fact]
    public async Task Without_a_marked_pipeline_dora_is_not_set_up_and_the_project_filter_keeps_to_its_project()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Run(profile, 7, 3, "succeeded"), Run(profile, 9, 3, "failed", project: "Payments"), Marked(profile, 9, "Payments"),
            PullRequest(profile, 3, 1));
        using var viewer = Viewer();

        var platform = await GetAsync(viewer, $"/api/insights/dora?connectionId={profile}&project=platform&window=90d");
        var payments = await GetAsync(viewer, $"/api/insights/dora?connectionId={profile}&project=Payments");

        Assert.Equal("notSetUp", platform.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, platform.GetProperty("current").GetProperty("changeFailureRate").ValueKind);
        // Pull request cycle time needs no marked pipeline.
        Assert.Equal(48, Number(platform.GetProperty("current"), "pullRequestCycleTimeHours")!.Value, 6);
        Assert.Equal((1.0, 0), (Number(payments.GetProperty("current"), "changeFailureRate")!.Value, payments.GetProperty("current").GetProperty("deployments").GetInt32()));
    }

    [Fact]
    public async Task Weekly_trends_run_monday_to_monday_with_runs_deployments_tests_and_pull_requests()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Marked(profile, 7),
            Run(profile, 7, 1, "succeeded", minutes: 10), Run(profile, 8, 2, "failed", minutes: 30), Run(profile, 8, 2.5, "canceled", minutes: 50),
            Run(profile, 8, 9, "succeeded", minutes: 20),
            new TestRunRecord
            {
                ProfileId = profile,
                Collection = "DefaultCollection",
                RunId = 1,
                Project = "Platform",
                DefinitionId = 8,
                PipelineName = "Pipeline 8",
                BuildId = 1,
                State = "Completed",
                Total = 10,
                Passed = 8,
                Failed = 2,
                CompletedDate = _now.AddDays(-1),
            },
            PullRequest(profile, 3, 1), PullRequest(profile, 10, null, status: "active"));
        using var viewer = Viewer();

        var body = await GetAsync(viewer, $"/api/insights/trends?connectionId={profile}&weeks=4");

        var weeks = body.GetProperty("weeks").EnumerateArray().ToList();
        Assert.Equal(["2026-10-26", "2026-11-02", "2026-11-09", "2026-11-16"], weeks.Select(week => week.GetProperty("start").GetString()));
        var last = weeks[^1];
        // Finished runs this week: a success and a failure (the canceled one is not counted for the rate).
        Assert.Equal((3, 0.5, 30.0), (last.GetProperty("runs").GetInt32(), Number(last, "runSuccessRate")!.Value, Number(last, "medianRunMinutes")!.Value));
        Assert.Equal((1, 0.0), (last.GetProperty("deployments").GetInt32(), Number(last, "deploymentFailureRate")!.Value));
        Assert.Equal(0.8, Number(last, "testPassRate")!.Value, 6);
        Assert.Equal((1, 1, 48.0), (last.GetProperty("pullRequestsOpened").GetInt32(), last.GetProperty("pullRequestsCompleted").GetInt32(),
            Number(last, "pullRequestCycleTimeHours")!.Value));
        Assert.Equal((1, 1.0), (weeks[2].GetProperty("runs").GetInt32(), Number(weeks[2], "runSuccessRate")!.Value));
        Assert.Null(Number(weeks[0], "testPassRate"));
        Assert.Equal(1, weeks[2].GetProperty("pullRequestsOpened").GetInt32());
    }

    [Theory]
    [InlineData("/api/insights/dora", "window=7d", "window")]
    [InlineData("/api/insights/trends", "weeks=3", "weeks")]
    [InlineData("/api/insights/trends", "weeks=14", "weeks")]
    [InlineData("/api/insights/dora", "collection=Nope", "collection")]
    public async Task Bad_input_is_a_field_error(string path, string query, string field)
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();

        using var response = await viewer.GetAsync($"{path}?connectionId={profile}&{query}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains($"\"{field}\"", await TestApi.BodyAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_connection_is_404_anonymous_is_refused_and_viewers_get_an_etag()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();

        using var unknown = await viewer.GetAsync($"/api/insights/dora?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);
        using var read = await viewer.GetAsync($"/api/insights/trends?connectionId={profile}", TestContext.Current.CancellationToken);
        using var refused = await anonymous.GetAsync($"/api/insights/dora?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
