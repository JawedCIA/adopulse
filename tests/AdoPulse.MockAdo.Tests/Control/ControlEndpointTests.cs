using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace AdoPulse.MockAdo.Tests.Control;

[Trait("Category", "Integration")]
public sealed class ControlEndpointTests : IDisposable
{
    private readonly MockAdoFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private HttpClient AdminClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(MockAdoFactory.AdminKeyHeader, MockAdoFactory.TestAdminKey);
        return client;
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement.Clone();

    public static TheoryData<string, string> ControlEndpoints => new()
    {
        { "POST", "/_mock/reset" },
        { "POST", "/_mock/advance?seconds=5" },
        { "POST", "/_mock/scenario" },
        { "GET", "/_mock/state" },
    };

    [Theory]
    [MemberData(nameof(ControlEndpoints))]
    public async Task Control_endpoints_require_the_admin_key(string method, string url)
    {
        using var anonymous = _factory.CreateClient();
        using var wrongKey = _factory.CreateClient();
        wrongKey.DefaultRequestHeaders.Add(MockAdoFactory.AdminKeyHeader, "not-the-admin-key-at-all");

        using var withoutKey = await anonymous.SendAsync(new HttpRequestMessage(new HttpMethod(method), url), TestContext.Current.CancellationToken);
        using var withWrongKey = await wrongKey.SendAsync(new HttpRequestMessage(new HttpMethod(method), url), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, withoutKey.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, withWrongKey.StatusCode);
    }

    [Fact]
    public async Task A_pat_does_not_open_control_endpoints()
    {
        using var client = _factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync("/_mock/state", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_admin_key_does_not_open_ado_routes()
    {
        using var client = AdminClient();

        using var response = await client.GetAsync("/DefaultCollection/_apis/projects?api-version=7.0", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task State_reports_the_world_summary()
    {
        using var client = AdminClient();

        using var response = await client.GetAsync("/_mock/state", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var state = await JsonAsync(response);
        Assert.Equal("default", state.GetProperty("scenario").GetString());
        Assert.Equal(0, state.GetProperty("step").GetInt64());
        Assert.Equal("2026-03-02T09:00:00Z", state.GetProperty("now").GetString());
        Assert.Equal(18, state.GetProperty("server").GetProperty("agents").GetInt32());
        Assert.Equal(2, state.GetProperty("server").GetProperty("pools").GetInt32());
        Assert.Equal(3, state.GetProperty("collections")[0].GetProperty("projects").GetInt32());
        Assert.False(state.GetProperty("collections")[0].TryGetProperty("agents", out _));
    }

    [Fact]
    public async Task Advance_moves_simulated_time()
    {
        using var client = AdminClient();

        using var response = await client.PostAsync("/_mock/advance?seconds=60", null, TestContext.Current.CancellationToken);

        var state = await JsonAsync(response);
        Assert.Equal(12, state.GetProperty("step").GetInt64());
        Assert.Equal("2026-03-02T09:01:00Z", state.GetProperty("now").GetString());
    }

    [Theory]
    [InlineData("seconds=0")]
    [InlineData("seconds=-1")]
    [InlineData("seconds=604801")]
    [InlineData("seconds=1.5")]
    [InlineData("seconds=abc")]
    [InlineData("seconds=")]
    [InlineData("")]
    public async Task Advance_rejects_seconds_outside_1_to_604800(string query)
    {
        using var client = AdminClient();

        using var response = await client.PostAsync($"/_mock/advance?{query}", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Advance_accepts_the_one_week_maximum()
    {
        using var client = AdminClient();

        using var response = await client.PostAsync("/_mock/advance?seconds=604800", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Reset_restores_the_initial_world()
    {
        using var client = AdminClient();
        await client.PostAsync("/_mock/advance?seconds=3600", null, TestContext.Current.CancellationToken);

        using var response = await client.PostAsync("/_mock/reset", null, TestContext.Current.CancellationToken);

        Assert.Equal(0, (await JsonAsync(response)).GetProperty("step").GetInt64());
    }

    [Fact]
    public async Task Scenario_is_switched_by_name()
    {
        using var client = AdminClient();

        using var response = await client.PostAsJsonAsync("/_mock/scenario", new { name = "large" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var state = await JsonAsync(response);
        Assert.Equal("large", state.GetProperty("scenario").GetString());
        Assert.Equal(200, state.GetProperty("server").GetProperty("agents").GetInt32());
    }

    [Fact]
    public async Task State_counts_the_server_pools_once_however_many_collections_share_them()
    {
        using var client = AdminClient();

        using var response = await client.PostAsJsonAsync("/_mock/scenario", new { name = "multi" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var state = await JsonAsync(response);
        Assert.Equal(["DefaultCollection", "Archive"], state.GetProperty("collections").EnumerateArray().Select(c => c.GetProperty("name").GetString()));
        Assert.Equal(6, state.GetProperty("server").GetProperty("pools").GetInt32());
        Assert.Equal(228, state.GetProperty("server").GetProperty("agents").GetInt32());
        Assert.Equal(228, state.GetProperty("server").GetProperty("agentsOnline").GetInt32());
    }

    [Theory]
    [InlineData("../appsettings")]
    [InlineData("default.json")]
    [InlineData("/etc/passwd")]
    [InlineData("nope")]
    [InlineData("")]
    public async Task Scenario_switch_rejects_paths_and_unknown_names(string name)
    {
        using var client = AdminClient();

        using var response = await client.PostAsJsonAsync("/_mock/scenario", new { name }, TestContext.Current.CancellationToken);
        using var state = await client.GetAsync("/_mock/state", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("default", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Equal("default", (await JsonAsync(state)).GetProperty("scenario").GetString());
    }

    [Fact]
    public async Task Scenario_switch_rejects_a_missing_body()
    {
        using var client = AdminClient();

        using var response = await client.PostAsync("/_mock/scenario", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Mock_refuses_to_start_without_an_admin_key()
    {
        var error = Assert.IsType<OptionsValidationException>(
            await StartupProbe.StartAsync(pat: MockAdoFactory.TestPat, adminKey: null));

        Assert.Contains("MockAdo:AdminKey", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mock_refuses_to_start_when_the_admin_key_equals_the_pat()
    {
        var error = Assert.IsType<OptionsValidationException>(
            await StartupProbe.StartAsync(pat: MockAdoFactory.TestPat, adminKey: MockAdoFactory.TestPat));

        Assert.Contains("MockAdo:AdminKey must differ from MockAdo:Pat", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(MockAdoFactory.TestPat, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Admin_key_is_compared_in_constant_time()
    {
        var root = typeof(ControlEndpointTests).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .Cast<System.Reflection.AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!;
        var handler = File.ReadAllText(Path.Combine(root, "src/AdoPulse.MockAdo/Control/MockAdminAuthenticationHandler.cs"));

        Assert.Contains("SecretComparer", handler, StringComparison.Ordinal);
        Assert.DoesNotContain("==", handler, StringComparison.Ordinal);
    }
}
