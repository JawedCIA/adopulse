using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AdoPulse.Api.Connections;
using AdoPulse.AzureDevOps;
using AdoPulse.Data;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AdoPulse.Api.Tests.Connections;

/// <summary>Criterion 8: POST /api/admin/connections/{id}/test runs the capability probe and saves what it found.</summary>
[Trait("Category", "Integration")]
public sealed class ConnectionTestTests : IDisposable
{
    private const string Pat = "sentinel-pat-for-probe-7a1c";
    private const string Password = "sentinel-password-for-probe-3d9e";
    private static readonly string[] _defaultCollection = ["DefaultCollection"];

    private readonly ScriptedAdo _ado = new();
    private readonly CapturingLogger _logs = new();
    private readonly TestApi _api;
    private readonly Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> _factory;

    public ConnectionTestTests()
    {
        _api = new TestApi(new Dictionary<string, string?> { ["RateLimiting:ConnectionTestPermitLimit"] = "3" });
        _factory = _api.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IAdoTransportProvider>(_ado);
            services.AddSingleton<ILoggerProvider>(_logs);
            services.Configure<LoggerFilterOptions>(filter =>
            {
                filter.Rules.Clear();
                filter.MinLevel = LogLevel.Trace;
            });
        }));
    }

    public void Dispose()
    {
        _factory.Dispose();
        _api.Dispose();
    }

    private HttpClient Admin()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestSignInHandler.UserHeader, "alice");
        client.DefaultRequestHeaders.Add(TestSignInHandler.GroupsHeader, ConnectionApi.Admins);
        client.DefaultRequestHeaders.Add(AdoPulse.Api.Security.AntiforgeryHeader.Name, AdoPulse.Api.Security.AntiforgeryHeader.Value);
        return client;
    }

    private static Task<ProfileJson> CreatePatAsync(HttpClient client) => ConnectionApi.CreateAsync(client, ConnectionApi.NewProfile(secret: Pat));

    private static Task<HttpResponseMessage> TestAsync(HttpClient client, Guid id) =>
        client.PostAsync($"{ConnectionApi.Admin}/{id}/test", content: null, TestContext.Current.CancellationToken);

    private async Task<ConnectionProfile> StoredAsync(Guid id)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().ConnectionProfiles.AsNoTracking()
            .SingleAsync(profile => profile.Id == id, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Testing_runs_the_probe_with_the_saved_pat_and_saves_the_result()
    {
        using var client = Admin();
        var profile = await CreatePatAsync(client);

        using var response = await TestAsync(client, profile.Id);
        var result = JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;
        var stored = await StoredAsync(profile.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(result.GetProperty("succeeded").GetBoolean());
        Assert.Equal("Connected. 7 of 7 areas available.", result.GetProperty("summary").GetString());
        Assert.Equal(7, result.GetProperty("areas").GetArrayLength());
        Assert.All(_ado.AuthorizationHeaders, header =>
            Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + Pat)), header));
        // Every request stays inside the configured collection (builds are checked under a project of it).
        Assert.All(_ado.Paths, path => Assert.StartsWith("/DefaultCollection/", path, StringComparison.Ordinal));
        Assert.NotNull(stored.ProbedAt);
        Assert.Equal("Connected. 7 of 7 areas available.", stored.ProbeSummary);
        Assert.Equal(["core", "distributedTask", "build", "workItems", "test", "git", "analytics"], stored.Capabilities);
        Assert.Equal(["available", "available", "available", "available", "available", "available", "available"], stored.ProbeAreas.Select(area => area.Status));
    }

    [Fact]
    public async Task The_profile_shows_the_last_test()
    {
        using var client = Admin();
        var profile = await CreatePatAsync(client);
        using (await TestAsync(client, profile.Id))
        {
        }

        var fetched = await client.GetFromJsonAsync<JsonElement>($"{ConnectionApi.Admin}/{profile.Id}", TestContext.Current.CancellationToken);

        Assert.Equal("Connected. 7 of 7 areas available.", fetched.GetProperty("probeSummary").GetString());
        Assert.Equal(JsonValueKind.String, fetched.GetProperty("probedAt").ValueKind);
        Assert.Equal("core", fetched.GetProperty("probeAreas")[0].GetProperty("area").GetString());
    }

    [Fact]
    public async Task A_refused_sign_in_is_reported_and_saved()
    {
        _ado.Status = HttpStatusCode.Unauthorized;
        using var client = Admin();
        var profile = await CreatePatAsync(client);

        using var response = await TestAsync(client, profile.Id);
        var result = JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;
        var stored = await StoredAsync(profile.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(result.GetProperty("succeeded").GetBoolean());
        Assert.Equal("Sign-in to Azure DevOps failed. Check the account and its token or password.", result.GetProperty("summary").GetString());
        Assert.Equal(stored.ProbeSummary, result.GetProperty("summary").GetString());
        Assert.Empty(stored.Capabilities);
        Assert.Empty(stored.ProbeAreas);
    }

    [Fact]
    public async Task A_windows_account_is_handed_to_the_client_with_its_password()
    {
        using var client = Admin();
        var profile = await ConnectionApi.CreateAsync(client, new
        {
            name = "Windows",
            kind = "Server",
            baseUrl = "https://ado.example.local",
            collections = _defaultCollection,
            apiVersion = "7.0",
            authMode = "WindowsCredentials",
            username = @"CONTOSO\svc-adopulse",
            secret = Password,
        });

        using var response = await TestAsync(client, profile.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var connection = Assert.Single(_ado.Connections);
        Assert.Equal(AdoAuthMode.WindowsCredentials, connection.AuthMode);
        Assert.Equal(@"CONTOSO\svc-adopulse", connection.Username);
        Assert.Equal(Password, connection.Secret);
        Assert.All(_ado.AuthorizationHeaders, Assert.Null);
    }

    [Fact]
    public async Task Secrets_never_reach_logs_or_responses_while_testing()
    {
        using var client = Admin();
        var pat = await CreatePatAsync(client);
        var windows = await ConnectionApi.CreateAsync(client, new
        {
            name = "Windows",
            kind = "Server",
            baseUrl = "https://ado.example.local",
            collections = _defaultCollection,
            apiVersion = "7.0",
            authMode = "WindowsCredentials",
            username = @"CONTOSO\svc-adopulse",
            secret = Password,
        });
        var bodies = new List<string>();
        foreach (var status in new[] { HttpStatusCode.OK, HttpStatusCode.Unauthorized, HttpStatusCode.ServiceUnavailable })
        {
            _ado.Status = status;
            foreach (var id in new[] { pat.Id, windows.Id })
            {
                using var response = await TestAsync(client, id);
                bodies.Add(await TestApi.BodyAsync(response));
            }
        }

        var messages = _logs.Messages;

        Assert.NotEmpty(messages);
        foreach (var secret in new[] { Pat, Password })
        {
            Assert.DoesNotContain(messages, message => message.Contains(secret, StringComparison.Ordinal));
            Assert.DoesNotContain(bodies, body => body.Contains(secret, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Only_admins_with_the_antiforgery_header_may_test()
    {
        using var admin = Admin();
        var profile = await CreatePatAsync(admin);
        using var viewer = _factory.CreateClient();
        viewer.DefaultRequestHeaders.Add(TestSignInHandler.UserHeader, "victor");
        viewer.DefaultRequestHeaders.Add(TestSignInHandler.GroupsHeader, ConnectionApi.Viewers);
        viewer.DefaultRequestHeaders.Add(AdoPulse.Api.Security.AntiforgeryHeader.Name, AdoPulse.Api.Security.AntiforgeryHeader.Value);
        admin.DefaultRequestHeaders.Remove(AdoPulse.Api.Security.AntiforgeryHeader.Name);

        using var asViewer = await TestAsync(viewer, profile.Id);
        using var withoutHeader = await TestAsync(admin, profile.Id);

        Assert.Equal(HttpStatusCode.Forbidden, asViewer.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, withoutHeader.StatusCode);
        Assert.Empty(_ado.Paths);
    }

    [Fact]
    public async Task An_unknown_profile_gets_404()
    {
        using var client = Admin();

        using var response = await TestAsync(client, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Testing_is_rate_limited_per_user()
    {
        using var client = Admin();
        var profile = await CreatePatAsync(client);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var allowed = await TestAsync(client, profile.Id);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var limited = await TestAsync(client, profile.Id);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public async Task A_secret_that_can_no_longer_be_decrypted_is_reported_without_calling_azure_devops()
    {
        using var client = Admin();
        var profile = await CreatePatAsync(client);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
            var stored = await db.ConnectionProfiles.SingleAsync(candidate => candidate.Id == profile.Id, TestContext.Current.CancellationToken);
            stored.ProtectedSecret = "not-a-protected-value";
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        using var response = await TestAsync(client, profile.Id);
        var result = JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;

        Assert.False(result.GetProperty("succeeded").GetBoolean());
        Assert.Contains("enter it again", result.GetProperty("summary").GetString(), StringComparison.Ordinal);
        Assert.Empty(_ado.Paths);
    }

    /// <summary>Stands in for Azure DevOps: answers every probe call with <see cref="Status"/>, recording what it saw.</summary>
    private sealed class ScriptedAdo : IAdoTransportProvider
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public List<string> Paths { get; } = [];

        public List<string?> AuthorizationHeaders { get; } = [];

        public List<AdoConnection> Connections { get; } = [];

        public HttpMessageHandler? Create(AdoConnection connection)
        {
            lock (Connections)
            {
                Connections.Add(connection);
            }
            return new Handler(this);
        }

        private sealed class Handler(ScriptedAdo owner) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                lock (owner.Paths)
                {
                    owner.Paths.Add(request.RequestUri!.AbsolutePath);
                    owner.AuthorizationHeaders.Add(request.Headers.Authorization?.ToString());
                }
                var body = request.RequestUri!.AbsolutePath.EndsWith("/projects", StringComparison.Ordinal)
                    ? "{\"count\":1,\"value\":[{\"id\":\"6f1b2c4a-0e1d-4a5b-9c8d-7e6f5a4b3c2d\",\"name\":\"Platform\"}]}"
                    : "{\"count\":1,\"value\":[{\"id\":1,\"name\":\"Windows\"}]}";
                return Task.FromResult(new HttpResponseMessage(owner.Status)
                {
                    Content = new StringContent(owner.Status == HttpStatusCode.OK ? body : "{}", Encoding.UTF8, "application/json"),
                });
            }
        }
    }
}
