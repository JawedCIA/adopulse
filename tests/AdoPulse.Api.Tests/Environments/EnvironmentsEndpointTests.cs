using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Environments;

/// <summary>F-067 criterion 3: deployments per environment, and per environment name across projects.</summary>
[Trait("Category", "Integration")]
public sealed class EnvironmentsEndpointTests : IDisposable
{
    // A Sunday: the week of now started on Monday 2026-11-16.
    private static readonly DateTimeOffset _now = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] _collections = ["DefaultCollection", "Archive"];

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));
    private long _nextRecord;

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

    private static EnvironmentScan Scan(Guid profile, int id, string name, string project = "Payments", string collection = "DefaultCollection") => new()
    {
        ProfileId = profile,
        Collection = collection,
        Project = project,
        EnvironmentId = id,
        Environment = name,
        BacklogOpen = false,
        ReadAt = _now.AddMinutes(-5),
        SeenAt = _now.AddMinutes(-5),
    };

    private EnvironmentDeployment Deployment(Guid profile, int environment, string name, double hoursAgo, string result = "succeeded",
        string project = "Payments", string pipeline = "Payments deploy") => new()
        {
            ProfileId = profile,
            Collection = "DefaultCollection",
            Project = project,
            EnvironmentId = environment,
            Environment = name,
            RecordId = ++_nextRecord,
            PipelineId = 12,
            Pipeline = pipeline,
            StageName = $"Deploy to {name}",
            Result = result,
            FinishTime = _now.AddHours(-hoursAgo),
        };

    private static EnvironmentScan Stage(Guid profile, int id, string name, int rank, string project = "Payments") => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        Project = project,
        Kind = EnvironmentKinds.Release,
        EnvironmentId = id,
        Environment = name,
        Rank = rank,
        ReleasePipelineId = 7,
        ReleasePipeline = $"{project} Release",
        BacklogOpen = false,
        ReadAt = _now.AddMinutes(-5),
        SeenAt = _now.AddMinutes(-5),
    };

    private EnvironmentDeployment Release(Guid profile, int stage, string name, double hoursAgo, string result = "succeeded") => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        Project = "Payments",
        Kind = EnvironmentKinds.Release,
        EnvironmentId = stage,
        Environment = name,
        RecordId = ++_nextRecord,
        PipelineId = 7,
        Pipeline = "Payments Release",
        StageName = name,
        Result = result,
        FinishTime = _now.AddHours(-hoursAgo),
    };

    private static async Task<JsonElement> GetAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        var text = await TestApi.BodyAsync(response);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private static JsonElement Environment(JsonElement body, string project, string name) =>
        body.GetProperty("environments").EnumerateArray()
            .Single(environment => environment.GetProperty("project").GetString() == project && environment.GetProperty("name").GetString() == name);

    [Fact]
    public async Task Each_environment_counts_finished_deployments_its_success_rate_last_deployment_and_time_between()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile, 5, "Production"),
            Deployment(profile, 5, "Production", 24 * 40),
            Deployment(profile, 5, "Production", 72),
            Deployment(profile, 5, "Production", 48, "succeededWithIssues"),
            Deployment(profile, 5, "Production", 30, "failed"),
            Deployment(profile, 5, "Production", 24, "abandoned"),
            Deployment(profile, 5, "Production", 12),
            Deployment(profile, 5, "Production", 6, "canceled"),
            Deployment(profile, 5, "Production", 2, "skipped", pipeline: "Hotfix"));
        using var viewer = Viewer();

        var body = await GetAsync(viewer, $"/api/insights/environments?connectionId={profile}");

        var production = Environment(body, "Payments", "Production");
        Assert.Equal("30d", body.GetProperty("window").GetString());
        // Six in 30 days but the canceled and skipped: 72, 48, 30, 24, and 12 hours ago; succeeded and succeededWithIssues are successes.
        Assert.Equal(5, production.GetProperty("deployments").GetInt32());
        Assert.Equal(3 / 5.0, production.GetProperty("successRate").GetDouble(), 6);
        // Successful ones 72, 48, and 12 hours ago: 24 and 36 hours apart.
        Assert.Equal(30, production.GetProperty("medianHoursBetween").GetDouble(), 6);
        var last = production.GetProperty("lastDeployment");
        Assert.Equal(("Hotfix", "skipped", _now.AddHours(-2)),
            (last.GetProperty("pipeline").GetString(), last.GetProperty("result").GetString(), last.GetProperty("finishTime").GetDateTimeOffset()));
        Assert.Equal(_now.AddMinutes(-5), body.GetProperty("freshness").EnumerateArray()
            .Single(freshness => freshness.GetProperty("collection").GetString() == "DefaultCollection").GetProperty("asOf").GetDateTimeOffset());
    }

    [Fact]
    public async Task Environments_with_the_same_name_add_up_across_projects_with_a_weekly_series_and_empty_ones_still_show()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile, 4, "Dev"), Scan(profile, 5, "Production"), Scan(profile, 104, "dev", "Billing"), Scan(profile, 105, "Production", "Billing"),
            Scan(profile, 106, "Sandbox", "Billing"),
            Deployment(profile, 4, "Dev", 1), Deployment(profile, 4, "Dev", 2), Deployment(profile, 4, "Dev", 24 * 8),
            Deployment(profile, 4, "Dev", 4, "canceled"),
            Deployment(profile, 104, "dev", 3, "failed", "Billing"),
            Deployment(profile, 5, "Production", 5), Deployment(profile, 105, "Production", 24 * 7 + 1, project: "Billing"));
        using var viewer = Viewer();

        var body = await GetAsync(viewer, $"/api/insights/environments?connectionId={profile}");

        var names = body.GetProperty("names").EnumerateArray().ToList();
        Assert.Equal(["Dev", "Production", "Sandbox"], names.Select(name => name.GetProperty("name").GetString()));
        var dev = names[0];
        Assert.Equal((2, 4, 0.75), (dev.GetProperty("environments").GetInt32(), dev.GetProperty("deployments").GetInt32(), dev.GetProperty("successRate").GetDouble()));
        // Weeks run Monday to Monday from the week holding the window's start (2026-10-23) to this one: 2026-10-19 to 2026-11-16.
        var weeks = body.GetProperty("weeks").EnumerateArray().Select(week => week.GetString()).ToList();
        Assert.Equal(["2026-10-19", "2026-10-26", "2026-11-02", "2026-11-09", "2026-11-16"], weeks);
        Assert.Equal([0, 0, 0, 1, 3], dev.GetProperty("weekly").EnumerateArray().Select(count => count.GetInt32()));
        Assert.Equal([0, 0, 0, 1, 1], names[1].GetProperty("weekly").EnumerateArray().Select(count => count.GetInt32()));
        var sandbox = Environment(body, "Billing", "Sandbox");
        Assert.Equal((0, JsonValueKind.Null, JsonValueKind.Null), (sandbox.GetProperty("deployments").GetInt32(),
            sandbox.GetProperty("successRate").ValueKind, sandbox.GetProperty("lastDeployment").ValueKind));
        Assert.Equal(["Billing", "Payments"], body.GetProperty("projects").EnumerateArray().Select(project => project.GetString()));
        Assert.Equal(["Dev", "Production", "Sandbox"], body.GetProperty("environmentNames").EnumerateArray().Select(name => name.GetString()));
    }

    [Fact]
    public async Task The_project_and_environment_filters_and_the_90_day_window_narrow_what_is_counted()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile, 4, "Dev"), Scan(profile, 5, "Production"), Scan(profile, 105, "Production", "Billing"),
            Deployment(profile, 4, "Dev", 1), Deployment(profile, 5, "Production", 24 * 60), Deployment(profile, 105, "Production", 1, project: "Billing"));
        using var viewer = Viewer();

        var project = await GetAsync(viewer, $"/api/insights/environments?connectionId={profile}&project=payments");
        var named = await GetAsync(viewer, $"/api/insights/environments?connectionId={profile}&environment=production&window=90d");
        var billing = await GetAsync(viewer, $"/api/insights/environments?connectionId={profile}&project=Billing");

        Assert.Equal(["Dev", "Production"], project.GetProperty("environments").EnumerateArray().Select(environment => environment.GetProperty("name").GetString()).Order());
        Assert.Equal(0, Environment(project, "Payments", "Production").GetProperty("deployments").GetInt32());
        Assert.Equal(["Billing", "Payments"], project.GetProperty("projects").EnumerateArray().Select(name => name.GetString()));
        Assert.Equal([("Billing", 1), ("Payments", 1)], named.GetProperty("environments").EnumerateArray()
            .Select(environment => (environment.GetProperty("project").GetString(), environment.GetProperty("deployments").GetInt32())).Order());
        // 90 days back from Sunday 2026-11-22 is Monday 2026-08-24: 13 weeks.
        Assert.Equal(13, named.GetProperty("weeks").GetArrayLength());
        Assert.Equal(["Dev", "Production"], named.GetProperty("environmentNames").EnumerateArray().Select(name => name.GetString()));
        // The names for the filter follow the project.
        Assert.Equal(["Production"], billing.GetProperty("environmentNames").EnumerateArray().Select(name => name.GetString()));
    }

    [Fact]
    public async Task Classic_release_stages_count_beside_yaml_environments_and_add_up_under_the_same_name()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile, 5, "Production"), Stage(profile, 5, "Production", 2), Stage(profile, 4, "QA", 1),
            Deployment(profile, 5, "Production", 3), Release(profile, 5, "Production", 2, "partiallySucceeded"), Release(profile, 5, "Production", 1, "failed"),
            Release(profile, 4, "QA", 4));
        using var viewer = Viewer();

        var all = await GetAsync(viewer, $"/api/insights/environments?connectionId={profile}");
        var release = await GetAsync(viewer, $"/api/insights/environments?connectionId={profile}&kind=release");
        var yaml = await GetAsync(viewer, $"/api/insights/environments?connectionId={profile}&kind=yaml");

        var production = all.GetProperty("names").EnumerateArray().Single(name => name.GetProperty("name").GetString() == "Production");
        // One YAML and two classic deployments; partiallySucceeded counts as a success.
        Assert.Equal((2, 3, 2 / 3.0), (production.GetProperty("environments").GetInt32(), production.GetProperty("deployments").GetInt32(),
            production.GetProperty("successRate").GetDouble()));
        var stage = all.GetProperty("environments").EnumerateArray().Single(environment => environment.GetProperty("kind").GetString() == "release"
            && environment.GetProperty("name").GetString() == "Production");
        Assert.Equal((2, "Payments Release", 2), (stage.GetProperty("deployments").GetInt32(), stage.GetProperty("releasePipeline").GetString(),
            stage.GetProperty("rank").GetInt32()));
        Assert.Equal(["release", "release"], release.GetProperty("environments").EnumerateArray().Select(environment => environment.GetProperty("kind").GetString()));
        Assert.Equal(["yaml"], yaml.GetProperty("environments").EnumerateArray().Select(environment => environment.GetProperty("kind").GetString()));
    }

    [Fact]
    public async Task Flows_put_classic_stages_in_their_pipelines_order_and_yaml_environments_in_order_of_their_names()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile, 1, "Live"), Scan(profile, 2, "Sandbox"), Scan(profile, 3, "UAT"), Scan(profile, 4, "Development"), Scan(profile, 5, "QA"),
            Scan(profile, 6, "PreProd"),
            Stage(profile, 41, "Canary", 2), Stage(profile, 40, "Smoke", 1), Stage(profile, 42, "Everyone", 3));
        using var viewer = Viewer();

        var body = await GetAsync(viewer, $"/api/insights/environments?connectionId={profile}");

        var flows = body.GetProperty("flows").EnumerateArray().ToList();
        Assert.Equal([("Payments", "yaml", true), ("Payments", "release", false)],
            flows.Select(flow => (flow.GetProperty("project").GetString(), flow.GetProperty("kind").GetString(), flow.GetProperty("orderFromNames").GetBoolean())));
        static string[] Names(JsonElement flow) => [.. flow.GetProperty("stages").EnumerateArray().Select(stage => stage.GetProperty("name").GetString()!)];
        Assert.Equal(["Development", "QA", "UAT", "PreProd", "Live", "Sandbox"], Names(flows[0]));
        Assert.Equal(["Smoke", "Canary", "Everyone"], Names(flows[1]));
        Assert.Equal(JsonValueKind.Null, flows[0].GetProperty("pipeline").ValueKind);
        Assert.Equal("Payments Release", flows[1].GetProperty("pipeline").GetString());
    }

    [Fact]
    public async Task The_collection_filter_narrows_environments_and_projects_to_that_collection()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Scan(profile, 4, "Dev"), Scan(profile, 4, "Dev", "Legacy", "Archive"));
        using var viewer = Viewer();

        var archive = await GetAsync(viewer, $"/api/insights/environments?connectionId={profile}&collection=Archive");
        var all = await GetAsync(viewer, $"/api/insights/environments?connectionId={profile}");

        // The connection's collections, for the filter, whichever is chosen.
        Assert.Equal(["DefaultCollection", "Archive"], archive.GetProperty("collections").EnumerateArray().Select(collection => collection.GetString()));
        Assert.Equal(["Legacy"], archive.GetProperty("projects").EnumerateArray().Select(project => project.GetString()));
        Assert.Equal(["Archive"], archive.GetProperty("environments").EnumerateArray().Select(environment => environment.GetProperty("collection").GetString()));
        Assert.Equal(["Legacy", "Payments"], all.GetProperty("projects").EnumerateArray().Select(project => project.GetString()));
        Assert.Equal(2, all.GetProperty("environments").GetArrayLength());
    }

    [Theory]
    [InlineData("kind=classic", "kind")]
    [InlineData("window=7d", "window")]
    [InlineData("collection=Nope", "collection")]
    public async Task Bad_input_is_a_field_error(string query, string field)
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();

        using var response = await viewer.GetAsync($"/api/insights/environments?connectionId={profile}&{query}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains($"\"{field}\"", await TestApi.BodyAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_connection_is_404_anonymous_is_refused_and_viewers_get_an_etag()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();

        using var unknown = await viewer.GetAsync($"/api/insights/environments?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);
        using var read = await viewer.GetAsync($"/api/insights/environments?connectionId={profile}", TestContext.Current.CancellationToken);
        using var refused = await anonymous.GetAsync($"/api/insights/environments?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(0, JsonDocument.Parse(await TestApi.BodyAsync(read)).RootElement.GetProperty("environments").GetArrayLength());
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
