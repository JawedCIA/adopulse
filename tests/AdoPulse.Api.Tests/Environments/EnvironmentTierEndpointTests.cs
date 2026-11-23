using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdoPulse.Api.Environments;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Environments;

/// <summary>F-068 criteria 1 to 3: tier defaults, the Admin mapping, and the tiers in the insights and the Overview.</summary>
[Trait("Category", "Integration")]
public sealed class EnvironmentTierEndpointTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] _collections = ["DefaultCollection"];
    private const string Tiers = "/api/admin/environments/tiers";

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));
    private long _next;

    public void Dispose() => _api.Dispose();

    [Theory]
    [InlineData("Dev", "Development")]
    [InlineData("development", "Development")]
    [InlineData("QA", "Test")]
    [InlineData("SIT-2", "Test")]
    [InlineData("Testing", "Test")]
    [InlineData("UAT", "Staging")]
    [InlineData("Staging-EU", "Staging")]
    [InlineData("PreProd", "Staging")]
    [InlineData("pre-prod", "Staging")]
    [InlineData("PPE", "Staging")]
    [InlineData("Prod", "Production")]
    [InlineData("PRD", "Production")]
    [InlineData("Live", "Production")]
    [InlineData("Production-West", "Production")]
    [InlineData("Sandbox", "Other")]
    [InlineData("Devops-tools", "Other")]
    public void Each_name_has_a_default_tier(string name, string tier)
    {
        Assert.Equal(tier, EnvironmentTiers.DefaultOf(name));
        Assert.Equal(["Development", "Test", "Staging", "Production", "Other"], EnvironmentTiers.All);
    }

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

    private static EnvironmentScan Scan(Guid profile, int id, string name, string project = "Payments", string kind = EnvironmentKinds.Yaml) => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        Project = project,
        Kind = kind,
        EnvironmentId = id,
        Environment = name,
        BacklogOpen = false,
        ReadAt = _now.AddMinutes(-5),
        SeenAt = _now.AddMinutes(-5),
    };

    private EnvironmentDeployment Deployment(Guid profile, int environment, string name, double hoursAgo, string project = "Payments") => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        Project = project,
        EnvironmentId = environment,
        Environment = name,
        RecordId = ++_next,
        Pipeline = "Deploy",
        Result = "succeeded",
        FinishTime = _now.AddHours(-hoursAgo),
    };

    private static async Task<JsonElement> GetAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        var text = await TestApi.BodyAsync(response);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private static List<(string Name, string Tier, string Default, bool Set, int Environments)> Names(JsonElement body) =>
        [.. body.GetProperty("names").EnumerateArray().Select(name => (name.GetProperty("name").GetString()!, name.GetProperty("tier").GetString()!,
            name.GetProperty("defaultTier").GetString()!, name.GetProperty("set").GetBoolean(), name.GetProperty("environments").GetInt32()))];

    [Fact]
    public async Task Admins_list_every_name_seen_with_its_tier_and_save_changes_with_an_audit_entry()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Scan(profile, 1, "Prod"), Scan(profile, 2, "Sandbox"), Scan(profile, 101, "prod", "Billing"),
            Scan(profile, 5, "Prod", kind: EnvironmentKinds.Release));
        using var admin = _api.AdminClient();

        var before = await GetAsync(admin, $"{Tiers}?connectionId={profile}");
        Assert.Equal([("Prod", "Production", "Production", false, 3), ("Sandbox", "Other", "Other", false, 1)], Names(before));
        Assert.Equal(["Development", "Test", "Staging", "Production", "Other"], before.GetProperty("tiers").EnumerateArray().Select(tier => tier.GetString()));
        using var saved = await admin.PutAsJsonAsync($"{Tiers}?connectionId={profile}", new
        {
            version = before.GetProperty("version").GetString(),
            names = new[] { new { name = "sandbox", tier = "Development" } },
        }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var after = await GetAsync(admin, $"{Tiers}?connectionId={profile}");

        Assert.Equal([("Prod", "Production", "Production", false, 3), ("Sandbox", "Development", "Other", true, 1)], Names(after));
        Assert.NotEqual(before.GetProperty("version").GetString(), after.GetProperty("version").GetString());
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        var audit = await db.AuditEntries.SingleAsync(entry => entry.Action == "environmentTiers.update", TestContext.Current.CancellationToken);
        Assert.Equal(profile.ToString(), audit.TargetId);
        Assert.Contains("Sandbox: Development", audit.Details, StringComparison.Ordinal);
        Assert.Equal(("SANDBOX", "Development"), await db.EnvironmentTierOverrides.Select(change => ValueTuple.Create(change.NameKey, change.Tier))
            .SingleAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Names_left_out_or_set_to_their_default_go_back_to_the_default_and_store_nothing()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Scan(profile, 1, "Prod"), Scan(profile, 2, "Sandbox"));
        using var admin = _api.AdminClient();
        var version = (await GetAsync(admin, $"{Tiers}?connectionId={profile}")).GetProperty("version").GetString();
        using var first = await admin.PutAsJsonAsync($"{Tiers}?connectionId={profile}",
            new { version, names = new[] { new { name = "Sandbox", tier = "Test" }, new { name = "Prod", tier = "Staging" } } }, TestContext.Current.CancellationToken);
        version = (await GetAsync(admin, $"{Tiers}?connectionId={profile}")).GetProperty("version").GetString();

        using var second = await admin.PutAsJsonAsync($"{Tiers}?connectionId={profile}",
            new { version, names = new[] { new { name = "Prod", tier = "Production" } } }, TestContext.Current.CancellationToken);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (first.StatusCode, second.StatusCode));
        Assert.All(Names(await GetAsync(admin, $"{Tiers}?connectionId={profile}")), name => Assert.False(name.Set));
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().EnvironmentTierOverrides.ToListAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("Sandbox", "Gold")]
    [InlineData("Nowhere", "Test")]
    public async Task An_unknown_tier_or_a_name_never_seen_is_a_field_error_and_an_old_list_is_refused(string name, string tier)
    {
        var profile = await ProfileAsync();
        await StoreAsync(Scan(profile, 2, "Sandbox"));
        using var admin = _api.AdminClient();
        var version = (await GetAsync(admin, $"{Tiers}?connectionId={profile}")).GetProperty("version").GetString();

        using var bad = await admin.PutAsJsonAsync($"{Tiers}?connectionId={profile}", new { version, names = new[] { new { name, tier } } },
            TestContext.Current.CancellationToken);
        using var first = await admin.PutAsJsonAsync($"{Tiers}?connectionId={profile}", new { version, names = Array.Empty<object>() },
            TestContext.Current.CancellationToken);
        using var stale = await admin.PutAsJsonAsync($"{Tiers}?connectionId={profile}", new { version, names = Array.Empty<object>() },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("\"names\"", await TestApi.BodyAsync(bad), StringComparison.Ordinal);
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Conflict), (first.StatusCode, stale.StatusCode));
    }

    [Fact]
    public async Task Only_admins_see_or_change_the_tiers()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();

        using var list = await viewer.GetAsync($"{Tiers}?connectionId={profile}", TestContext.Current.CancellationToken);
        using var change = await viewer.PutAsJsonAsync($"{Tiers}?connectionId={profile}", new { version = Guid.Empty.ToString(), names = Array.Empty<object>() },
            TestContext.Current.CancellationToken);

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (list.StatusCode, change.StatusCode));
    }

    [Fact]
    public async Task Insights_give_each_environment_its_tier_add_up_by_tier_filter_by_tier_and_order_flows_by_tier()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile, 1, "Prod"), Scan(profile, 2, "Sandbox"), Scan(profile, 3, "Live"), Scan(profile, 4, "QA"),
            Deployment(profile, 1, "Prod", 1), Deployment(profile, 3, "Live", 2), Deployment(profile, 2, "Sandbox", 3), Deployment(profile, 4, "QA", 4),
            new EnvironmentTierOverride { ProfileId = profile, NameKey = "SANDBOX", Name = "Sandbox", Tier = "Development" });
        using var viewer = Viewer();

        var body = await GetAsync(viewer, $"/api/insights/environments?connectionId={profile}");
        var production = await GetAsync(viewer, $"/api/insights/environments?connectionId={profile}&tier=Production");

        Assert.Equal([("Live", "Production"), ("Prod", "Production"), ("QA", "Test"), ("Sandbox", "Development")],
            body.GetProperty("environments").EnumerateArray().Select(environment => (environment.GetProperty("name").GetString(), environment.GetProperty("tier").GetString())).Order());
        var tiers = body.GetProperty("tiers").EnumerateArray().ToList();
        Assert.Equal([("Development", 1, 1), ("Test", 1, 1), ("Production", 2, 2)],
            tiers.Select(tier => (tier.GetProperty("tier").GetString(), tier.GetProperty("environments").GetInt32(), tier.GetProperty("deployments").GetInt32())));
        Assert.Equal(2, tiers[2].GetProperty("weekly").EnumerateArray().Sum(count => count.GetInt32()));
        Assert.Equal(["Sandbox", "QA", "Live", "Prod"], body.GetProperty("flows")[0].GetProperty("stages").EnumerateArray().Select(stage => stage.GetProperty("name").GetString()));
        Assert.Equal(["Live", "Prod"], production.GetProperty("environments").EnumerateArray().Select(environment => environment.GetProperty("name").GetString()).Order());
        using var bad = await viewer.GetAsync($"/api/insights/environments?connectionId={profile}&tier=Gold", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("\"tier\"", await TestApi.BodyAsync(bad), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_overview_counts_production_deployments_by_the_mapped_tier()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile, 1, "Prod"), Scan(profile, 2, "Edge"),
            Deployment(profile, 1, "Prod", 1), Deployment(profile, 2, "Edge", 2), Deployment(profile, 2, "Edge", 3),
            new EnvironmentTierOverride { ProfileId = profile, NameKey = "EDGE", Name = "Edge", Tier = "Production" },
            new EnvironmentTierOverride { ProfileId = profile, NameKey = "PROD", Name = "Prod", Tier = "Staging" });
        using var viewer = Viewer();

        var overview = await GetAsync(viewer, $"/api/ops/overview?connectionId={profile}");

        Assert.Equal(2, overview.GetProperty("productionDeployments").GetProperty("value").GetInt32());
    }
}
