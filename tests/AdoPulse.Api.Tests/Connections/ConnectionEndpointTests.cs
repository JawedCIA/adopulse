using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Connections;

[Trait("Category", "Integration")]
public sealed class ConnectionEndpointTests : IDisposable
{
    private static readonly string[] _twoCollections = ["DefaultCollection", "Second"];

    private readonly TestApi _api = new();

    public void Dispose() => _api.Dispose();

    private async Task<List<AuditEntry>> AuditAsync()
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().AuditEntries
            .OrderBy(entry => entry.Id).ToListAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Admins_create_read_update_and_delete_profiles()
    {
        using var client = _api.AdminClient();

        var created = await ConnectionApi.CreateAsync(client, ConnectionApi.NewProfile());
        var fetched = await client.GetFromJsonAsync<ProfileJson>($"{ConnectionApi.Admin}/{created.Id}", TestContext.Current.CancellationToken);
        using var update = await client.PutAsJsonAsync($"{ConnectionApi.Admin}/{created.Id}", new
        {
            name = "Mock ADO",
            kind = "Server",
            baseUrl = "https://ado2.example.local",
            collections = _twoCollections,
            apiVersion = "7.0",
            authMode = "Pat",
            version = created.Version,
        }, TestContext.Current.CancellationToken);
        var updated = await update.Content.ReadFromJsonAsync<ProfileJson>(TestContext.Current.CancellationToken);
        using var delete = await client.DeleteAsync($"{ConnectionApi.Admin}/{created.Id}?version={updated!.Version}", TestContext.Current.CancellationToken);
        using var gone = await client.GetAsync($"{ConnectionApi.Admin}/{created.Id}", TestContext.Current.CancellationToken);

        Assert.Equal(created.Id, fetched!.Id);
        Assert.Equal(created.Version, fetched.Version);
        Assert.Equal(created.Collections, fetched.Collections);
        Assert.Equal(created.BaseUrl, fetched.BaseUrl);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal("https://ado2.example.local", updated.BaseUrl);
        Assert.Equal(["DefaultCollection", "Second"], updated.Collections);
        Assert.NotEqual(created.Version, updated.Version);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task Viewers_list_names_for_the_selector_but_cannot_manage()
    {
        using var admin = _api.AdminClient();
        await ConnectionApi.CreateAsync(admin, ConnectionApi.NewProfile("Zeta"));
        await ConnectionApi.CreateAsync(admin, ConnectionApi.NewProfile("Alpha"));
        using var viewer = _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

        var summaries = await viewer.GetFromJsonAsync<JsonElement>("/api/connections", TestContext.Current.CancellationToken);
        using var manage = await viewer.GetAsync(ConnectionApi.Admin, TestContext.Current.CancellationToken);

        Assert.Equal(["Alpha", "Zeta"], summaries.EnumerateArray().Select(item => item.GetProperty("name").GetString()));
        // Exactly these fields: the collection names (F-077, for each page's Collection filter), never the URL, auth, or secrets.
        Assert.All(summaries.EnumerateArray(), item => Assert.Equal(["id", "name", "collections"], item.EnumerateObject().Select(p => p.Name)));
        Assert.All(summaries.EnumerateArray(), item =>
            Assert.Equal(["DefaultCollection"], item.GetProperty("collections").EnumerateArray().Select(c => c.GetString())));
        Assert.Equal(HttpStatusCode.Forbidden, manage.StatusCode);
    }

    [Fact]
    public async Task Changes_without_the_antiforgery_header_are_rejected()
    {
        using var client = _api.Factory.CreateClientAs("alice", ConnectionApi.Admins);

        using var response = await client.PostAsJsonAsync(ConnectionApi.Admin, ConnectionApi.NewProfile(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await AuditAsync());
    }

    [Fact]
    public async Task A_stale_version_gets_409_and_changes_nothing()
    {
        using var client = _api.AdminClient();
        var created = await ConnectionApi.CreateAsync(client, ConnectionApi.NewProfile());

        using var stale = await client.PutAsJsonAsync($"{ConnectionApi.Admin}/{created.Id}", new
        {
            name = "Renamed",
            kind = "Server",
            baseUrl = created.BaseUrl,
            collections = created.Collections,
            apiVersion = "7.0",
            authMode = "Pat",
            version = Guid.NewGuid(),
        }, TestContext.Current.CancellationToken);
        using var staleDelete = await client.DeleteAsync($"{ConnectionApi.Admin}/{created.Id}?version={Guid.NewGuid()}", TestContext.Current.CancellationToken);
        var after = await client.GetFromJsonAsync<ProfileJson>($"{ConnectionApi.Admin}/{created.Id}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, staleDelete.StatusCode);
        Assert.Equal("Mock ADO", after!.Name);
    }

    [Fact]
    public async Task Validation_errors_come_back_per_field()
    {
        using var client = _api.AdminClient();

        using var response = await client.PostAsJsonAsync(ConnectionApi.Admin, new
        {
            name = "",
            kind = "Server",
            baseUrl = "http://ado.example.local",
            collections = Array.Empty<string>(),
            apiVersion = "7.0",
            authMode = "Pat",
        }, TestContext.Current.CancellationToken);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var fields = problem.GetProperty("errors").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal);
        Assert.Equal(["baseUrl", "collections", "name", "secret"], fields);
    }

    [Fact]
    public async Task Duplicate_names_are_rejected_as_a_field_error()
    {
        using var client = _api.AdminClient();
        await ConnectionApi.CreateAsync(client, ConnectionApi.NewProfile("Mock ADO"));

        using var response = await client.PostAsJsonAsync(ConnectionApi.Admin, ConnectionApi.NewProfile("MOCK ado"), TestContext.Current.CancellationToken);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(problem.GetProperty("errors").TryGetProperty("name", out _));
    }

    [Fact]
    public async Task Unknown_profiles_get_404()
    {
        using var client = _api.AdminClient();

        using var response = await client.GetAsync($"{ConnectionApi.Admin}/{Guid.NewGuid()}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Every_change_is_audited_with_who_what_when_and_where()
    {
        using var client = _api.AdminClient();
        var created = await ConnectionApi.CreateAsync(client, ConnectionApi.NewProfile());
        using var update = await client.PutAsJsonAsync($"{ConnectionApi.Admin}/{created.Id}", new
        {
            name = "Mock ADO",
            kind = "Server",
            baseUrl = created.BaseUrl,
            collections = created.Collections,
            apiVersion = "7.0",
            authMode = "Pat",
            secret = "a-rotated-pat-value",
            version = created.Version,
        }, TestContext.Current.CancellationToken);
        var updated = await update.Content.ReadFromJsonAsync<ProfileJson>(TestContext.Current.CancellationToken);
        using var delete = await client.DeleteAsync($"{ConnectionApi.Admin}/{created.Id}?version={updated!.Version}", TestContext.Current.CancellationToken);

        var audit = await AuditAsync();

        Assert.Equal(
            ["connection.created", "connection.secret.set", "connection.updated", "connection.secret.set", "connection.deleted"],
            audit.Select(entry => entry.Action));
        Assert.All(audit, entry =>
        {
            Assert.Equal("alice", entry.Actor);
            Assert.Equal(created.Id.ToString(), entry.TargetId);
            Assert.Equal(ApiFactory.ClientAddress.ToString(), entry.ClientIp);
            Assert.True(entry.At > DateTimeOffset.UtcNow.AddMinutes(-5));
        });
    }

    [Theory]
    [InlineData("GET", "/api/connections")]
    [InlineData("GET", "/api/admin/connections")]
    [InlineData("GET", "/api/admin/connections/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/admin/connections")]
    [InlineData("PUT", "/api/admin/connections/00000000-0000-0000-0000-000000000001")]
    [InlineData("DELETE", "/api/admin/connections/00000000-0000-0000-0000-000000000001?version=00000000-0000-0000-0000-000000000002")]
    public async Task Anonymous_requests_get_401_and_change_nothing(string method, string path)
    {
        using var client = _api.Factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Add(AdoPulse.Api.Security.AntiforgeryHeader.Name, AdoPulse.Api.Security.AntiforgeryHeader.Value);
        if (method is "POST" or "PUT")
        {
            request.Content = JsonContent.Create(ConnectionApi.NewProfile());
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await AuditAsync());
    }

    [Fact]
    public async Task Oversized_bodies_get_413_and_change_nothing()
    {
        // Real Kestrel: the in-memory TestServer does not enforce request body size limits.
        await using var api = await StartupProbe.RunAsync(new Dictionary<string, string?>
        {
            ["Auth:Mode"] = "DevelopmentLocal",
            ["Auth:DevelopmentUser:Name"] = "dev-admin",
            ["Auth:DevelopmentUser:Roles:0"] = "Admin",
        }, environment: "Development");
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(AdoPulse.Api.Security.AntiforgeryHeader.Name, AdoPulse.Api.Security.AntiforgeryHeader.Value);
        var withinLimit = await ConnectionApi.CreateAsync(client, ConnectionApi.NewProfile("Within the limit"));
        var oversized = new
        {
            name = "Too large",
            kind = "Server",
            baseUrl = "https://ado.example.local",
            collections = new[] { "DefaultCollection" },
            apiVersion = "7.0",
            authMode = "Pat",
            secret = "example-pat-for-tests-only",
            trustedCaBundlePath = new string('a', AdoPulse.Api.Connections.ConnectionEndpoints.MaxRequestBodyBytes),
        };

        using var response = await client.PostAsJsonAsync(ConnectionApi.Admin, oversized, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var profiles = await client.GetFromJsonAsync<ProfileJson[]>(ConnectionApi.Admin, TestContext.Current.CancellationToken);
        Assert.Equal([withinLimit.Id], profiles!.Select(profile => profile.Id));
    }
}
