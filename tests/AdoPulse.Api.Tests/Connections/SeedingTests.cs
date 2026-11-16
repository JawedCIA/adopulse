using System.Net.Http.Json;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Connections;

[Trait("Category", "Integration")]
public sealed class SeedingTests
{
    private static Dictionary<string, string?> Seed(string baseUrl = "https://seeded.example.local") => new()
    {
        ["Connections:Seed:0:Name"] = "Seeded",
        ["Connections:Seed:0:Kind"] = "Server",
        ["Connections:Seed:0:BaseUrl"] = baseUrl,
        ["Connections:Seed:0:Collections:0"] = "DefaultCollection",
        ["Connections:Seed:0:ApiVersion"] = "7.0",
        ["Connections:Seed:0:AuthMode"] = "Pat",
        ["Connections:Seed:0:Secret"] = "seeded-pat-from-environment",
    };

    [Fact]
    public async Task Seeds_a_new_profile_with_its_secret_from_configuration()
    {
        using var api = new TestApi(Seed());
        using var client = api.AdminClient();

        var profiles = await client.GetFromJsonAsync<ProfileJson[]>(ConnectionApi.Admin, TestContext.Current.CancellationToken);

        var seeded = Assert.Single(profiles!);
        Assert.Equal("Seeded", seeded.Name);
        Assert.True(seeded.HasSecret);
        await using var scope = api.Factory.Services.CreateAsyncScope();
        var audit = await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().AuditEntries.ToListAsync(TestContext.Current.CancellationToken);
        Assert.Contains(audit, entry => entry.Action == "connection.created" && entry.Actor == "configuration");
    }

    [Fact]
    public async Task Seeds_a_windows_account_with_its_username()
    {
        using var api = new TestApi(new Dictionary<string, string?>
        {
            ["Connections:Seed:0:Name"] = "Seeded Windows",
            ["Connections:Seed:0:Kind"] = "Server",
            ["Connections:Seed:0:BaseUrl"] = "https://ado.example.local",
            ["Connections:Seed:0:Collections:0"] = "DefaultCollection",
            ["Connections:Seed:0:AuthMode"] = "WindowsCredentials",
            ["Connections:Seed:0:Username"] = @"CONTOSO\svc-adopulse",
            ["Connections:Seed:0:Secret"] = "example-domain-password",
        });
        using var client = api.AdminClient();

        var seeded = Assert.Single((await client.GetFromJsonAsync<ProfileJson[]>(ConnectionApi.Admin, TestContext.Current.CancellationToken))!);

        Assert.Equal("WindowsCredentials", seeded.AuthMode);
        Assert.Equal(@"CONTOSO\svc-adopulse", seeded.Username);
        Assert.True(seeded.HasSecret);
    }

    [Fact]
    public async Task Never_overwrites_an_existing_profile()
    {
        using var database = new TestDatabaseFile();
        var settings = new Dictionary<string, string?>(Seed()) { ["Database:MigrateOnStartup"] = "true" };
        using (var first = new ApiFactory(database, settings, testSignIn: true))
        {
            using var client = first.CreateClientAs("alice", ConnectionApi.Admins);
            client.DefaultRequestHeaders.Add(AdoPulse.Api.Security.AntiforgeryHeader.Name, AdoPulse.Api.Security.AntiforgeryHeader.Value);
            var seeded = (await client.GetFromJsonAsync<ProfileJson[]>(ConnectionApi.Admin, TestContext.Current.CancellationToken))!.Single();
            using var edit = await client.PutAsJsonAsync($"{ConnectionApi.Admin}/{seeded.Id}", new
            {
                name = "Seeded",
                kind = "Server",
                baseUrl = "https://edited.example.local",
                collections = seeded.Collections,
                apiVersion = "7.0",
                authMode = "Pat",
                version = seeded.Version,
            }, TestContext.Current.CancellationToken);
            Assert.Equal(System.Net.HttpStatusCode.OK, edit.StatusCode);
        }

        using var second = new ApiFactory(database, settings, testSignIn: true);
        using var after = second.CreateClientAs("alice", ConnectionApi.Admins);
        var profiles = await after.GetFromJsonAsync<ProfileJson[]>(ConnectionApi.Admin, TestContext.Current.CancellationToken);

        Assert.Equal("https://edited.example.local", Assert.Single(profiles!).BaseUrl);
    }

    [Fact]
    public async Task An_invalid_seed_stops_startup_with_the_field_errors()
    {
        var error = await StartupProbe.StartAsync(Seed(baseUrl: "http://not-loopback.example.local"));

        var invalid = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("Connections:Seed:0", invalid.Message, StringComparison.Ordinal);
        Assert.Contains("baseUrl", invalid.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("seeded-pat-from-environment", invalid.Message, StringComparison.Ordinal);
    }
}
