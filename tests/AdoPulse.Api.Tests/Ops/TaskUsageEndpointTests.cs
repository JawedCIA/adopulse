using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Ops;

/// <summary>F-085 criteria 3 and 4: GET /api/ops/tasks and GET /api/ops/tasks/usage.</summary>
[Trait("Category", "Integration")]
public sealed class TaskUsageEndpointTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid _nuGet = Guid.Parse("a0f00001-0000-4000-8000-000000000001");
    private static readonly Guid _dotNet = Guid.Parse("a0f00002-0000-4000-8000-000000000002");
    private static readonly Guid _vsTest = Guid.Parse("a0f00003-0000-4000-8000-000000000003");

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));

    public void Dispose() => _api.Dispose();

    private HttpClient Viewer() => _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

    private static int _nextProfile;

    private async Task<Guid> ProfileAsync(params string[] collections)
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, new
        {
            name = $"Tasks ADO {Interlocked.Increment(ref _nextProfile)}",
            kind = "Server",
            baseUrl = "https://ado.example.local/tfs",
            collections = collections.Length == 0 ? ["DefaultCollection"] : collections,
            apiVersion = "7.0",
            authMode = "Pat",
            secret = "example-pat-for-tests-only",
        });
        return profile.Id;
    }

    private static TaskUsage Usage(
        Guid profile, int definition, Guid task, string name, string version, DateTimeOffset? finished = null,
        string collection = "DefaultCollection", string project = "Platform") => new()
        {
            ProfileId = profile,
            Collection = collection,
            Project = project,
            DefinitionId = definition,
            DefinitionName = $"Pipeline {definition:00}",
            TaskId = task,
            TaskName = name,
            TaskVersion = version,
            BuildId = definition * 100,
            BuildNumber = $"20261204.{definition}",
            FinishTime = finished ?? _now.AddHours(-1),
        };

    private async Task StoreAsync(params TaskUsage[] usages)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        db.TaskUsages.AddRange(usages);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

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

    private static JsonElement Task(JsonElement body, Guid id) =>
        body.GetProperty("tasks").EnumerateArray().Single(task => task.GetProperty("taskId").GetGuid() == id);

    [Fact]
    public async Task Each_task_has_its_pipelines_its_major_versions_and_when_it_was_last_seen()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Usage(profile, 1, _nuGet, "NuGetCommand", "2.247.1", _now.AddHours(-5)),
            Usage(profile, 2, _nuGet, "NuGetCommand", "2.246.0", _now.AddHours(-2)),
            Usage(profile, 3, _nuGet, "NuGet", "1.238.0", _now.AddHours(-3)),
            // One pipeline at two versions counts once in the task, and once in each version.
            Usage(profile, 4, _dotNet, "DotNetCoreCLI", "2.247.1"),
            Usage(profile, 4, _dotNet, "DotNetCoreCLI", "1.238.0"),
            Usage(profile, 4, _nuGet, "NuGetCommand", "10.0.1", _now.AddHours(-4)));

        var body = await GetAsync($"/api/ops/tasks?connectionId={profile}");

        var nuGet = Task(body, _nuGet);
        // The name of the most recent run read; versions newest major first, compared as numbers.
        Assert.Equal(("NuGetCommand", 4, _now.AddHours(-2)), (nuGet.GetProperty("name").GetString(), nuGet.GetProperty("pipelines").GetInt32(), nuGet.GetProperty("lastSeen").GetDateTimeOffset()));
        Assert.Equal([("10", 1), ("2", 2), ("1", 1)],
            nuGet.GetProperty("versions").EnumerateArray().Select(v => (v.GetProperty("major").GetString(), v.GetProperty("pipelines").GetInt32())));
        var dotNet = Task(body, _dotNet);
        Assert.Equal(1, dotNet.GetProperty("pipelines").GetInt32());
        Assert.Equal([("2", 1), ("1", 1)], dotNet.GetProperty("versions").EnumerateArray().Select(v => (v.GetProperty("major").GetString(), v.GetProperty("pipelines").GetInt32())));
        // Most used first.
        Assert.Equal([_nuGet, _dotNet], body.GetProperty("tasks").EnumerateArray().Select(task => task.GetProperty("taskId").GetGuid()));
        Assert.Equal(4, body.GetProperty("pipelineCount").GetInt32());
        Assert.Equal(90, body.GetProperty("retentionDays").GetInt32());
        Assert.Equal(["Pipeline 01", "Pipeline 02", "Pipeline 03", "Pipeline 04"],
            body.GetProperty("pipelines").EnumerateArray().Select(p => p.GetProperty("pipelineName").GetString()));
    }

    [Fact]
    public async Task Tasks_follow_the_collection_filter_and_other_connections_are_not_mixed_in()
    {
        var profile = await ProfileAsync("DefaultCollection", "Archive");
        var other = await ProfileAsync();
        await StoreAsync(
            Usage(profile, 1, _nuGet, "NuGetCommand", "2.247.1"),
            Usage(profile, 1, _vsTest, "VSTest", "2.247.2", collection: "Archive"),
            Usage(other, 1, _dotNet, "DotNetCoreCLI", "2.247.1"));

        var all = await GetAsync($"/api/ops/tasks?connectionId={profile}");
        var archive = await GetAsync($"/api/ops/tasks?connectionId={profile}&collection=Archive");

        Assert.Equal(2, all.GetProperty("tasks").GetArrayLength());
        Assert.Equal(2, all.GetProperty("freshness").GetArrayLength());
        Assert.Equal([_vsTest], archive.GetProperty("tasks").EnumerateArray().Select(task => task.GetProperty("taskId").GetGuid()));
        Assert.Equal(["Archive"], archive.GetProperty("freshness").EnumerateArray().Select(f => f.GetProperty("collection").GetString()));
    }

    [Fact]
    public async Task A_connection_never_collected_has_no_tasks_and_says_so_in_its_freshness()
    {
        var profile = await ProfileAsync();

        var body = await GetAsync($"/api/ops/tasks?connectionId={profile}");

        Assert.Equal(0, body.GetProperty("tasks").GetArrayLength());
        var freshness = Assert.Single(body.GetProperty("freshness").EnumerateArray());
        Assert.Equal("never", freshness.GetProperty("collectorState").GetString());
        Assert.Equal(JsonValueKind.Null, freshness.GetProperty("asOf").ValueKind);
    }

    [Fact]
    public async Task Usage_lists_the_pipelines_of_a_task_or_the_tasks_of_a_pipeline_with_a_link_to_the_run_read()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Usage(profile, 2, _nuGet, "NuGetCommand", "2.247.1"),
            Usage(profile, 1, _nuGet, "NuGetCommand", "1.238.0", project: "Web"),
            Usage(profile, 1, _vsTest, "VSTest", "2.247.2", project: "Web"),
            Usage(profile, 1, _dotNet, "DotNetCoreCLI", "2.247.1", project: "Web"));

        var byTask = await GetAsync($"/api/ops/tasks/usage?connectionId={profile}&taskId={_nuGet}");
        var byPipeline = await GetAsync($"/api/ops/tasks/usage?connectionId={profile}&definitionId=1");

        // A task's pipelines by pipeline name; a pipeline's tasks by task name.
        Assert.Equal([("Pipeline 01", "1.238.0"), ("Pipeline 02", "2.247.1")],
            byTask.GetProperty("rows").EnumerateArray().Select(row => (row.GetProperty("pipelineName").GetString(), row.GetProperty("taskVersion").GetString())));
        Assert.Equal(["DotNetCoreCLI", "NuGetCommand", "VSTest"],
            byPipeline.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("taskName").GetString()));
        var row = byTask.GetProperty("rows")[0];
        Assert.Equal(("DefaultCollection", "Web", 1, 100, "20261204.1", _now.AddHours(-1)),
            (row.GetProperty("collection").GetString(), row.GetProperty("project").GetString(), row.GetProperty("definitionId").GetInt32(),
             row.GetProperty("buildId").GetInt32(), row.GetProperty("buildNumber").GetString(), row.GetProperty("finishTime").GetDateTimeOffset()));
        Assert.Equal("https://ado.example.local/tfs/DefaultCollection/Web/_build/results?buildId=100", row.GetProperty("runUrl").GetString());
        Assert.Equal(JsonValueKind.Null, byTask.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task Usage_pages_with_top_and_the_cursor_without_gaps_or_repeats()
    {
        var profile = await ProfileAsync();
        await StoreAsync([.. Enumerable.Range(1, 7).Select(d => Usage(profile, d, _nuGet, "NuGetCommand", "2.247.1"))]);

        var names = new List<string?>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var body = await GetAsync($"/api/ops/tasks/usage?connectionId={profile}&taskId={_nuGet}&top=3" + (cursor is null ? "" : $"&cursor={cursor}"));
            names.AddRange(body.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("pipelineName").GetString()));
            cursor = body.GetProperty("nextCursor").GetString();
            pages++;
        }
        while (cursor is not null && pages < 10);

        Assert.Equal(3, pages);
        Assert.Equal([.. Enumerable.Range(1, 7).Select(d => $"Pipeline {d:00}")], names);
    }

    [Theory]
    [InlineData("/api/ops/tasks/usage", "taskId=nuget", "taskId")]
    [InlineData("/api/ops/tasks/usage", "definitionId=abc", "definitionId")]
    [InlineData("/api/ops/tasks/usage", "definitionId=-1", "definitionId")]
    [InlineData("/api/ops/tasks/usage", "top=0", "top")]
    [InlineData("/api/ops/tasks/usage", "top=501", "top")]
    [InlineData("/api/ops/tasks/usage", "cursor=not-a-cursor", "cursor")]
    [InlineData("/api/ops/tasks", "collection=Nowhere", "collection")]
    public async Task A_bad_filter_is_a_field_error(string path, string query, string field)
    {
        var profile = await ProfileAsync();

        var errors = await FieldErrorsAsync($"{path}?connectionId={profile}&{query}");

        Assert.True(errors.TryGetProperty(field, out _), $"no error for {field}");
    }

    [Theory]
    [InlineData("/api/ops/tasks")]
    [InlineData("/api/ops/tasks/usage")]
    public async Task A_missing_connection_is_a_field_error_and_an_unknown_one_is_404(string path)
    {
        Assert.True((await FieldErrorsAsync(path)).TryGetProperty("connectionId", out _));

        using var client = Viewer();
        using var response = await client.GetAsync($"{path}?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/ops/tasks")]
    [InlineData("/api/ops/tasks/usage")]
    public async Task Viewers_may_read_with_an_etag_and_compression_and_anonymous_requests_are_refused(string path)
    {
        var profile = await ProfileAsync();
        await StoreAsync([.. Enumerable.Range(1, 40).Select(d => Usage(profile, d, _nuGet, "NuGetCommand", "2.247.1"))]);
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{path}?connectionId={profile}");
        request.Headers.AcceptEncoding.ParseAdd("gzip");

        using var read = await viewer.SendAsync(request, TestContext.Current.CancellationToken);
        using var refused = await anonymous.GetAsync($"{path}?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(["gzip"], read.Content.Headers.ContentEncoding);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
