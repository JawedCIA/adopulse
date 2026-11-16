using System.Net;
using System.Net.Http.Headers;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Ops;

/// <summary>Criteria 4 and 5: ETags and compression on the Ops read endpoints, and nowhere else.</summary>
[Trait("Category", "Integration")]
public sealed class OpsCachingTests : IDisposable
{
    private static readonly DateTimeOffset _capturedAt = new(2026, 11, 16, 9, 0, 0, TimeSpan.Zero);

    private readonly List<IDisposable> _owned = [];

    public void Dispose()
    {
        foreach (var item in Enumerable.Reverse(_owned))
        {
            item.Dispose();
        }
    }

    private TestApi Api(IReadOnlyDictionary<string, string?>? settings = null)
    {
        var api = new TestApi(settings);
        _owned.Add(api);
        return api;
    }

    private static HttpClient Viewer(TestApi api) => api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

    private static async Task<Guid> ProfileWithAgentsAsync(TestApi api, int agents, DateTimeOffset? at = null)
    {
        using var admin = api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, ConnectionApi.NewProfile());
        await AddAgentsAsync(api, profile.Id, agents, at ?? _capturedAt);
        return profile.Id;
    }

    private static async Task AddAgentsAsync(TestApi api, Guid profile, int agents, DateTimeOffset at)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        db.AgentSnapshots.AddRange(Enumerable.Range(1, agents).Select(id => new AgentSnapshot
        {
            ProfileId = profile,
            Collection = "DefaultCollection",
            PoolId = 1,
            PoolName = "Linux",
            AgentId = id,
            AgentName = $"build-agent-with-a-long-name-{id:000}",
            Status = "online",
            Enabled = true,
            Version = "3.230.0",
            CapturedAt = at,
        }));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, string url, string? ifNoneMatch = null, string? acceptEncoding = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (ifNoneMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        }
        if (acceptEncoding is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept-Encoding", acceptEncoding);
        }
        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Ops_responses_carry_an_etag_and_tell_caches_to_revalidate_privately()
    {
        var api = Api();
        var profile = await ProfileWithAgentsAsync(api, 3);
        using var client = Viewer(api);

        using var response = await GetAsync(client, $"/api/ops/pools/1/agents?connectionId={profile}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        Assert.True(response.Headers.CacheControl?.Private);
        Assert.True(response.Headers.CacheControl?.NoCache);
    }

    [Fact]
    public async Task A_matching_if_none_match_gets_304_with_no_body()
    {
        var api = Api();
        var profile = await ProfileWithAgentsAsync(api, 3);
        using var client = Viewer(api);
        using var first = await GetAsync(client, $"/api/ops/pools/1/agents?connectionId={profile}");

        using var second = await GetAsync(client, $"/api/ops/pools/1/agents?connectionId={profile}", first.Headers.ETag!.ToString());

        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
        Assert.Empty(await second.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
        Assert.Equal(first.Headers.ETag, second.Headers.ETag);
    }

    [Fact]
    public async Task A_new_snapshot_changes_the_etag()
    {
        var api = Api();
        var profile = await ProfileWithAgentsAsync(api, 3);
        using var client = Viewer(api);
        using var first = await GetAsync(client, $"/api/ops/pools?connectionId={profile}");

        await AddAgentsAsync(api, profile, 4, _capturedAt.AddSeconds(30));
        using var second = await GetAsync(client, $"/api/ops/pools?connectionId={profile}", first.Headers.ETag!.ToString());

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.NotEqual(first.Headers.ETag, second.Headers.ETag);
    }

    [Fact]
    public async Task A_valid_etag_without_sign_in_gets_401_never_304()
    {
        var api = Api();
        var profile = await ProfileWithAgentsAsync(api, 3);
        using var viewer = Viewer(api);
        using var first = await GetAsync(viewer, $"/api/ops/pools/1/agents?connectionId={profile}");
        using var anonymous = api.Factory.CreateClient();

        using var response = await GetAsync(anonymous, $"/api/ops/pools/1/agents?connectionId={profile}", first.Headers.ETag!.ToString());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Errors_and_other_endpoints_get_no_etag()
    {
        var api = Api();
        using var client = Viewer(api);

        using var missing = await GetAsync(client, $"/api/ops/pools?connectionId={Guid.NewGuid()}");
        using var me = await GetAsync(client, "/api/me");

        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Null(missing.Headers.ETag);
        Assert.Null(me.Headers.ETag);
    }

    [Theory]
    [InlineData("br", "br")]
    [InlineData("gzip", "gzip")]
    [InlineData("gzip, deflate, br", "br")]
    public async Task Large_ops_responses_are_compressed(string acceptEncoding, string expected)
    {
        var api = Api();
        var profile = await ProfileWithAgentsAsync(api, 60);
        using var client = Viewer(api);

        using var response = await GetAsync(client, $"/api/ops/pools/1/agents?connectionId={profile}", acceptEncoding: acceptEncoding);

        Assert.Equal([expected], response.Content.Headers.ContentEncoding);
        Assert.Contains("Accept-Encoding", response.Headers.Vary);
    }

    [Fact]
    public async Task Small_ops_responses_are_not_compressed()
    {
        var api = Api();
        var profile = await ProfileWithAgentsAsync(api, 1);
        using var client = Viewer(api);

        using var response = await GetAsync(client, $"/api/ops/pools/1/agents?connectionId={profile}", acceptEncoding: "br");

        Assert.True((await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)).Length < 1024);
        Assert.Empty(response.Content.Headers.ContentEncoding);
    }

    [Fact]
    public async Task Other_endpoints_are_never_compressed_however_large()
    {
        var api = Api();
        using var admin = api.AdminClient();
        for (var index = 0; index < 12; index++)
        {
            await ConnectionApi.CreateAsync(admin, ConnectionApi.NewProfile($"A connection with a fairly long name number {index}"));
        }
        admin.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("br"));

        using var response = await admin.GetAsync(ConnectionApi.Admin, TestContext.Current.CancellationToken);

        Assert.True((await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)).Length > 1024);
        Assert.Empty(response.Content.Headers.ContentEncoding);
    }

    [Fact]
    public async Task Compression_can_be_switched_off()
    {
        var api = Api(new Dictionary<string, string?> { ["ResponseCompression:Enabled"] = "false" });
        var profile = await ProfileWithAgentsAsync(api, 60);
        using var client = Viewer(api);

        using var response = await GetAsync(client, $"/api/ops/pools/1/agents?connectionId={profile}", acceptEncoding: "br");

        Assert.Empty(response.Content.Headers.ContentEncoding);
        Assert.NotNull(response.Headers.ETag);
    }
}
