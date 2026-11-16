using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Connections;

[Trait("Category", "Integration")]
public sealed class WindowsCredentialsTests : IDisposable
{
    private const string Account = @"CONTOSO\svc-adopulse";
    private const string Password = "sentinel-domain-password-5e1";

    private readonly TestApi _api = new();

    public void Dispose() => _api.Dispose();

    private static object Profile(string authMode, string? secret, string? username, Guid? version = null) => new
    {
        name = "Prod ADO",
        kind = "Server",
        baseUrl = "https://ado.example.local",
        collections = new[] { "DefaultCollection" },
        apiVersion = "7.0",
        authMode,
        secret,
        username,
        version,
    };

    private async Task<ConnectionProfile> StoredAsync(Guid id)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().ConnectionProfiles.AsNoTracking()
            .SingleAsync(profile => profile.Id == id, TestContext.Current.CancellationToken);
    }

    private async Task<List<AuditEntry>> AuditAsync()
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().AuditEntries.AsNoTracking()
            .OrderBy(entry => entry.Id).ToListAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_windows_account_is_saved_with_its_password_encrypted_and_never_returned()
    {
        using var client = _api.AdminClient();

        using var response = await client.PostAsJsonAsync(ConnectionApi.Admin, Profile("WindowsCredentials", Password, Account),
            TestContext.Current.CancellationToken);
        var body = await TestApi.BodyAsync(response);
        var created = JsonSerializer.Deserialize<ProfileJson>(body, JsonSerializerOptions.Web)!;
        var stored = await StoredAsync(created.Id);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("WindowsCredentials", created.AuthMode);
        Assert.Equal(Account, created.Username);
        Assert.True(created.HasSecret);
        Assert.DoesNotContain(Password, body, StringComparison.Ordinal);
        Assert.Equal(Account, stored.Username);
        Assert.NotNull(stored.ProtectedSecret);
        Assert.DoesNotContain(Password, stored.ProtectedSecret, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Pat", "WindowsCredentials", @"CONTOSO\svc")]
    [InlineData("WindowsCredentials", "Pat", null)]
    public async Task Changing_between_secret_modes_needs_a_new_secret(string from, string to, string? username)
    {
        using var client = _api.AdminClient();
        var created = await ConnectionApi.CreateAsync(client,
            Profile(from, "the-first-secret", from == "WindowsCredentials" ? Account : null));

        using var update = await client.PutAsJsonAsync($"{ConnectionApi.Admin}/{created.Id}",
            Profile(to, secret: null, username, created.Version), TestContext.Current.CancellationToken);
        var errors = JsonDocument.Parse(await TestApi.BodyAsync(update)).RootElement.GetProperty("errors");

        Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);
        Assert.True(errors.TryGetProperty("secret", out _));
        Assert.Equal(from, (await StoredAsync(created.Id)).AuthMode);
    }

    [Fact]
    public async Task Leaving_the_password_blank_on_edit_keeps_it()
    {
        using var client = _api.AdminClient();
        var created = await ConnectionApi.CreateAsync(client, Profile("WindowsCredentials", Password, Account));
        var before = (await StoredAsync(created.Id)).ProtectedSecret;

        using var update = await client.PutAsJsonAsync($"{ConnectionApi.Admin}/{created.Id}",
            Profile("WindowsCredentials", secret: null, Account, created.Version), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal(before, (await StoredAsync(created.Id)).ProtectedSecret);
    }

    [Fact]
    public async Task Switching_to_integrated_removes_the_account_and_its_password()
    {
        using var client = _api.AdminClient();
        var created = await ConnectionApi.CreateAsync(client, Profile("WindowsCredentials", Password, Account));

        using var update = await client.PutAsJsonAsync($"{ConnectionApi.Admin}/{created.Id}",
            Profile("Integrated", secret: null, username: null, created.Version), TestContext.Current.CancellationToken);
        var stored = await StoredAsync(created.Id);

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Null(stored.Username);
        Assert.Null(stored.ProtectedSecret);
    }

    [Fact]
    public async Task A_username_change_is_audited_without_the_password()
    {
        using var client = _api.AdminClient();
        var created = await ConnectionApi.CreateAsync(client, Profile("WindowsCredentials", Password, Account));

        using (await client.PutAsJsonAsync($"{ConnectionApi.Admin}/{created.Id}",
            Profile("WindowsCredentials", secret: null, @"CONTOSO\svc-other", created.Version), TestContext.Current.CancellationToken))
        {
        }
        var audit = await AuditAsync();

        Assert.Contains(audit, entry => entry.Action == "connection.updated" && (entry.Details ?? "").Contains("username", StringComparison.Ordinal));
        Assert.DoesNotContain(audit, entry => $"{entry.Details}".Contains(Password, StringComparison.Ordinal));
    }
}
