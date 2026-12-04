using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Ops;

/// <summary>F-088 criterion 3: GET /api/ops/deployments/active.</summary>
[Trait("Category", "Integration")]
public sealed class ActiveDeploymentsEndpointTests : IDisposable
{
    private const string Path = "/api/ops/deployments/active";
    private static readonly DateTimeOffset _now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));

    public void Dispose() => _api.Dispose();

    private HttpClient Viewer() => _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

    private static int _nextProfile;

    private async Task<Guid> ProfileAsync(params string[] collections)
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, new
        {
            name = $"Deploying ADO {Interlocked.Increment(ref _nextProfile)}",
            kind = "Server",
            baseUrl = "https://ado.example.local/tfs",
            collections = collections.Length == 0 ? ["DefaultCollection"] : collections,
            apiVersion = "7.0",
            authMode = "Pat",
            secret = "example-pat-for-tests-only",
        });
        return profile.Id;
    }

    private static ActiveDeployment Active(Guid profile, long id, string state, DateTimeOffset queued, DateTimeOffset? started = null,
        string collection = "DefaultCollection", string project = "Platform", string kind = EnvironmentKinds.Yaml, string? operation = null) => new()
        {
            ProfileId = profile,
            Collection = collection,
            Project = project,
            Kind = kind,
            EnvironmentId = 4,
            Environment = "Production",
            RecordId = id,
            PipelineId = 12,
            Pipeline = $"Deploy {id}",
            ReleaseName = kind == EnvironmentKinds.Release ? "Release-30" : null,
            State = state,
            OperationStatus = operation,
            QueueTime = queued,
            StartTime = started,
            CapturedAt = _now.AddSeconds(-30),
        };

    private async Task StoreAsync(ActiveDeployment[] rows, params (Guid Profile, string Collection, string Project)[] scans)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        db.ActiveDeployments.AddRange(rows);
        db.ActiveDeploymentScans.AddRange(scans.Select(scan => new ActiveDeploymentScan
        {
            ProfileId = scan.Profile,
            Collection = scan.Collection,
            Project = scan.Project,
            TriedAt = _now.AddSeconds(-30),
            ReadAt = _now.AddSeconds(-30),
        }));
        db.CollectorRuns.AddRange(scans.Select(scan => scan.Collection).Distinct().Select(collection => new CollectorRun
        {
            ProfileId = scans[0].Profile,
            Collection = collection,
            Job = "activeDeployments",
            StartedAt = _now.AddSeconds(-31),
            FinishedAt = _now.AddSeconds(-30),
            Outcome = CollectorRun.Succeeded,
            ItemCount = rows.Length,
        }));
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
    public async Task Lists_deployments_in_progress_longest_running_first_then_waiting_ones_longest_waiting_first_with_counts()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            [
                Active(profile, 1, ActiveDeploymentStates.InProgress, _now.AddMinutes(-6), _now.AddMinutes(-5)),
                Active(profile, 2, ActiveDeploymentStates.InProgress, _now.AddMinutes(-21), _now.AddMinutes(-20)),
                Active(profile, 3, ActiveDeploymentStates.Waiting, _now.AddMinutes(-2)),
                Active(profile, 4, ActiveDeploymentStates.Waiting, _now.AddMinutes(-9), kind: EnvironmentKinds.Release, operation: "queuedForAgent", project: "Payments"),
            ],
            (profile, "DefaultCollection", "Platform"), (profile, "DefaultCollection", "Payments"));

        var body = await GetAsync($"{Path}?connectionId={profile}");

        Assert.Equal((2, 2, 2), (body.GetProperty("inProgress").GetInt32(), body.GetProperty("waiting").GetInt32(), body.GetProperty("projectsRead").GetInt32()));
        var rows = body.GetProperty("deployments").EnumerateArray().ToList();
        Assert.Equal(["Deploy 2", "Deploy 1", "Deploy 4", "Deploy 3"], rows.Select(row => row.GetProperty("pipeline").GetString()));
        var release = rows[2];
        Assert.Equal(("DefaultCollection", "Payments", "release", "Production", "Release-30", "waiting", "queuedForAgent"),
            (release.GetProperty("collection").GetString(), release.GetProperty("project").GetString(), release.GetProperty("kind").GetString(),
            release.GetProperty("environment").GetString(), release.GetProperty("releaseName").GetString(), release.GetProperty("state").GetString(),
            release.GetProperty("operationStatus").GetString()));
        Assert.Equal(_now.AddMinutes(-9), release.GetProperty("queueTime").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, release.GetProperty("startTime").ValueKind);
        Assert.Equal(_now.AddSeconds(-30), release.GetProperty("capturedAt").GetDateTimeOffset());
        var freshness = Assert.Single(body.GetProperty("freshness").EnumerateArray());
        Assert.Equal(_now.AddSeconds(-30), freshness.GetProperty("asOf").GetDateTimeOffset());
    }

    [Fact]
    public async Task Follows_the_collection_filter_and_other_connections_are_not_mixed_in()
    {
        var profile = await ProfileAsync("DefaultCollection", "Archive");
        var other = await ProfileAsync();
        await StoreAsync(
            [
                Active(profile, 1, ActiveDeploymentStates.InProgress, _now.AddMinutes(-6), _now.AddMinutes(-5)),
                Active(profile, 2, ActiveDeploymentStates.InProgress, _now.AddMinutes(-6), _now.AddMinutes(-5), collection: "Archive"),
                Active(other, 3, ActiveDeploymentStates.InProgress, _now.AddMinutes(-6), _now.AddMinutes(-5)),
            ],
            (profile, "DefaultCollection", "Platform"), (profile, "Archive", "Platform"));

        var all = await GetAsync($"{Path}?connectionId={profile}");
        var archive = await GetAsync($"{Path}?connectionId={profile}&collection=Archive");

        Assert.Equal(["Deploy 1", "Deploy 2"], all.GetProperty("deployments").EnumerateArray().Select(row => row.GetProperty("pipeline").GetString()).Order());
        Assert.Equal(["Deploy 2"], archive.GetProperty("deployments").EnumerateArray().Select(row => row.GetProperty("pipeline").GetString()));
        Assert.Equal(1, archive.GetProperty("projectsRead").GetInt32());
    }

    [Fact]
    public async Task A_connection_never_collected_has_nothing_and_says_so_in_its_freshness()
    {
        var profile = await ProfileAsync();

        var body = await GetAsync($"{Path}?connectionId={profile}");

        Assert.Equal((0, 0, 0), (body.GetProperty("deployments").GetArrayLength(), body.GetProperty("projectsRead").GetInt32(), body.GetProperty("inProgress").GetInt32()));
        var freshness = Assert.Single(body.GetProperty("freshness").EnumerateArray());
        Assert.Equal("never", freshness.GetProperty("collectorState").GetString());
    }

    [Fact]
    public async Task A_missing_connection_or_unknown_collection_is_a_field_error_and_an_unknown_connection_is_404()
    {
        var profile = await ProfileAsync();
        using var client = Viewer();
        var token = TestContext.Current.CancellationToken;

        using var missing = await client.GetAsync(Path, token);
        using var collection = await client.GetAsync($"{Path}?connectionId={profile}&collection=Nowhere", token);
        using var unknown = await client.GetAsync($"{Path}?connectionId={Guid.NewGuid()}", token);

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.True(JsonDocument.Parse(await TestApi.BodyAsync(missing)).RootElement.GetProperty("errors").TryGetProperty("connectionId", out _));
        Assert.Equal(HttpStatusCode.BadRequest, collection.StatusCode);
        Assert.True(JsonDocument.Parse(await TestApi.BodyAsync(collection)).RootElement.GetProperty("errors").TryGetProperty("collection", out _));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Viewers_may_read_with_an_etag_and_compression_and_anonymous_requests_are_refused()
    {
        var profile = await ProfileAsync();
        await StoreAsync([.. Enumerable.Range(1, 40).Select(id => Active(profile, id, ActiveDeploymentStates.InProgress, _now.AddMinutes(-6), _now.AddMinutes(-5)))],
            (profile, "DefaultCollection", "Platform"));
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Path}?connectionId={profile}");
        request.Headers.AcceptEncoding.ParseAdd("gzip");

        using var read = await viewer.SendAsync(request, TestContext.Current.CancellationToken);
        using var refused = await anonymous.GetAsync($"{Path}?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(["gzip"], read.Content.Headers.ContentEncoding);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
