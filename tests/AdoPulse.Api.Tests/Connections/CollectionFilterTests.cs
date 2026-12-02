using System.Net;
using System.Text.Json;

namespace AdoPulse.Api.Tests.Connections;

/// <summary>
/// F-077 criterion 3: every endpoint behind a page takes an optional <c>collection</c>, and one the connection does
/// not have is a 400 field error. They share one resolver (OpsEndpoints.ResolveAsync); these tests prove each page's
/// endpoints use it. The pool endpoints (pools, agents, queue, waits) take no collection, since pools belong to the
/// server (F-081): a collection parameter is ignored there.
/// </summary>
[Trait("Category", "Integration")]
public sealed class CollectionFilterTests : IDisposable
{
    private static readonly string[] _two = ["DefaultCollection", "Archive"];
    private readonly TestApi _api = new();

    public void Dispose() => _api.Dispose();

    [Theory]
    [InlineData("/api/ops/overview")]
    [InlineData("/api/ops/overview/timeline")]
    [InlineData("/api/ops/runs/running")]
    [InlineData("/api/ops/runs/failed")]
    [InlineData("/api/insights/work-items")]
    [InlineData("/api/insights/tests")]
    [InlineData("/api/insights/pull-requests")]
    [InlineData("/api/insights/attachments")]
    [InlineData("/api/insights/environments")]
    [InlineData("/api/insights/dora")]
    [InlineData("/api/insights/trends")]
    [InlineData("/api/platform/health")]
    [InlineData("/api/usage")]
    [InlineData("/api/admin/usage/people")]
    public async Task A_collection_the_connection_does_not_have_is_a_field_error(string path)
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, ConnectionApi.NewProfile());
        // Admin endpoints (usage per person) need an Admin; the rest a Viewer.
        using var client = path.StartsWith("/api/admin/", StringComparison.Ordinal)
            ? _api.AdminClient()
            : _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

        using var response = await client.GetAsync($"{path}?connectionId={profile.Id}&collection=Nowhere", TestContext.Current.CancellationToken);
        using var body = JsonDocument.Parse(await TestApi.BodyAsync(response));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(body.RootElement.GetProperty("errors").TryGetProperty("collection", out var errors), path);
        Assert.Contains("no collection named 'Nowhere'", errors[0].GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/api/ops/pools")]
    [InlineData("/api/ops/pools/1/agents")]
    [InlineData("/api/ops/agents")]
    [InlineData("/api/ops/queue")]
    [InlineData("/api/ops/queue/waits")]
    [InlineData("/api/ops/queue/waits?poolId=1")]
    public async Task The_server_wide_pool_endpoints_ignore_a_collection_parameter(string path)
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, new
        {
            name = "Two collections",
            kind = "Server",
            baseUrl = "https://ado.example.local",
            collections = _two,
            apiVersion = "7.0",
            authMode = "Pat",
            secret = "example-pat-for-tests-only",
        });
        using var viewer = _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);
        var separator = path.Contains('?', StringComparison.Ordinal) ? '&' : '?';

        using var response = await viewer.GetAsync($"{path}{separator}connectionId={profile.Id}&collection=Nowhere", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/ops/runs/running")]
    [InlineData("/api/insights/work-items")]
    [InlineData("/api/usage")]
    public async Task A_collection_the_connection_has_is_accepted_ignoring_case(string path)
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, ConnectionApi.NewProfile());
        using var viewer = _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

        using var response = await viewer.GetAsync($"{path}?connectionId={profile.Id}&collection=defaultcollection", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
