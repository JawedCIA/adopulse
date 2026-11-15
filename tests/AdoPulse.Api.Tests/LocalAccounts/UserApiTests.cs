using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace AdoPulse.Api.Tests.LocalAccounts;

[Trait("Category", "Integration")]
public sealed class UserApiTests : IDisposable
{
    private const string Temporary = "a temporary passphrase";

    private readonly LocalAccountsApi _api = new();

    public void Dispose() => _api.Dispose();

    private sealed record UserJson(
        Guid Id, string Username, string Role, bool Enabled, bool MustChangePassword, bool LockedOut,
        DateTimeOffset? LastSignInAt, DateTimeOffset CreatedAt, Guid Version);

    private async Task<HttpClient> AdminAsync()
    {
        await _api.AddUserAsync("root", role: "Admin");
        return await _api.SignedInAsync("root");
    }

    private static async Task<UserJson> CreateAsync(HttpClient client, string username, string role = "Viewer")
    {
        using var response = await client.PostAsJsonAsync(LocalAccountsApi.Users, new { username, role, password = Temporary },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<UserJson>(TestContext.Current.CancellationToken))!;
    }

    private static Task<HttpResponseMessage> UpdateAsync(HttpClient client, UserJson user, string role, bool enabled, Guid? version = null) =>
        client.PutAsJsonAsync($"{LocalAccountsApi.Users}/{user.Id}", new { role, enabled, version = version ?? user.Version },
            TestContext.Current.CancellationToken);

    private static async Task<UserJson> GetAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<UserJson>($"{LocalAccountsApi.Users}/{id}", TestContext.Current.CancellationToken))!;

    [Fact]
    public async Task Admins_create_list_update_reset_and_delete_users()
    {
        using var admin = await AdminAsync();

        var created = await CreateAsync(admin, "bob", "Operator");
        var listed = await admin.GetFromJsonAsync<UserJson[]>(LocalAccountsApi.Users, TestContext.Current.CancellationToken);
        using var update = await UpdateAsync(admin, created, "Admin", enabled: true);
        var updated = (await update.Content.ReadFromJsonAsync<UserJson>(TestContext.Current.CancellationToken))!;
        using var reset = await admin.PostAsJsonAsync($"{LocalAccountsApi.Users}/{created.Id}/password",
            new { password = "another temporary one", version = updated.Version }, TestContext.Current.CancellationToken);
        var afterReset = (await reset.Content.ReadFromJsonAsync<UserJson>(TestContext.Current.CancellationToken))!;
        using var delete = await admin.DeleteAsync($"{LocalAccountsApi.Users}/{created.Id}?version={afterReset.Version}",
            TestContext.Current.CancellationToken);
        using var gone = await admin.GetAsync($"{LocalAccountsApi.Users}/{created.Id}", TestContext.Current.CancellationToken);

        Assert.Equal("Operator", created.Role);
        Assert.True(created.MustChangePassword);
        Assert.Equal(["bob", "root"], listed!.Select(user => user.Username));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal("Admin", updated.Role);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.True(afterReset.MustChangePassword);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task A_new_user_signs_in_with_the_temporary_password_and_must_change_it()
    {
        using var admin = await AdminAsync();
        await CreateAsync(admin, "bob");

        using var bob = await _api.SignedInAsync("bob", Temporary);
        var me = await bob.GetFromJsonAsync<JsonElement>("/api/me", TestContext.Current.CancellationToken);

        Assert.True(me.GetProperty("mustChangePassword").GetBoolean());
    }

    [Fact]
    public async Task Responses_never_include_the_hash_or_the_stamp()
    {
        using var admin = await AdminAsync();
        await CreateAsync(admin, "bob");
        var stored = await _api.UserAsync("bob");

        using var list = await admin.GetAsync(LocalAccountsApi.Users, TestContext.Current.CancellationToken);
        var body = await TestApi.BodyAsync(list);

        Assert.DoesNotContain("hash", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("stamp", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(stored.PasswordHash, body, StringComparison.Ordinal);
        Assert.DoesNotContain(stored.SecurityStamp.ToString(), body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Temporary, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Validation_errors_come_back_per_field_without_the_password()
    {
        using var admin = await AdminAsync();

        using var response = await admin.PostAsJsonAsync(LocalAccountsApi.Users,
            new { username = "has space", role = "Superuser", password = "tiny-secret" }, TestContext.Current.CancellationToken);
        var body = await TestApi.BodyAsync(response);
        var errors = JsonDocument.Parse(body).RootElement.GetProperty("errors");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(errors.TryGetProperty("username", out _));
        Assert.True(errors.TryGetProperty("role", out _));
        Assert.True(errors.TryGetProperty("password", out _));
        Assert.DoesNotContain("tiny-secret", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Duplicate_usernames_are_rejected_regardless_of_case()
    {
        using var admin = await AdminAsync();
        await CreateAsync(admin, "bob");

        using var response = await admin.PostAsJsonAsync(LocalAccountsApi.Users,
            new { username = "BOB", role = "Viewer", password = Temporary }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement.GetProperty("errors").TryGetProperty("username", out _));
    }

    [Fact]
    public async Task A_stale_version_gets_409_and_changes_nothing()
    {
        using var admin = await AdminAsync();
        var bob = await CreateAsync(admin, "bob");
        using (await UpdateAsync(admin, bob, "Operator", enabled: true))
        {
        }

        using var stale = await UpdateAsync(admin, bob, "Admin", enabled: true);

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("Operator", (await GetAsync(admin, bob.Id)).Role);
    }

    [Fact]
    public async Task Admins_cannot_demote_disable_or_delete_themselves()
    {
        using var admin = await AdminAsync();
        await CreateAsync(admin, "other-admin", "Admin");
        var root = (await admin.GetFromJsonAsync<UserJson[]>(LocalAccountsApi.Users, TestContext.Current.CancellationToken))!
            .Single(user => user.Username == "root");

        using var demote = await UpdateAsync(admin, root, "Viewer", enabled: true);
        using var disable = await UpdateAsync(admin, root, "Admin", enabled: false);
        using var delete = await admin.DeleteAsync($"{LocalAccountsApi.Users}/{root.Id}?version={root.Version}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, demote.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, disable.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
        Assert.Contains("own", await TestApi.BodyAsync(demote), StringComparison.Ordinal);
        var stored = await _api.UserAsync("root");
        Assert.Equal("Admin", stored.Role);
        Assert.True(stored.Enabled);
    }

    [Fact]
    public async Task Changing_a_role_or_disabling_a_user_ends_their_sessions()
    {
        using var admin = await AdminAsync();
        await _api.AddUserAsync("bob", role: "Operator");
        await _api.AddUserAsync("carol", role: "Viewer");
        using var bob = await _api.SignedInAsync("bob");
        using var carol = await _api.SignedInAsync("carol");
        var users = (await admin.GetFromJsonAsync<UserJson[]>(LocalAccountsApi.Users, TestContext.Current.CancellationToken))!;

        using (await UpdateAsync(admin, users.Single(user => user.Username == "bob"), "Viewer", enabled: true))
        using (await UpdateAsync(admin, users.Single(user => user.Username == "carol"), "Viewer", enabled: false))
        {
        }
        using var bobMe = await bob.GetAsync("/api/me", TestContext.Current.CancellationToken);
        using var carolMe = await carol.GetAsync("/api/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, bobMe.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, carolMe.StatusCode);
    }

    [Fact]
    public async Task Resetting_a_password_unlocks_the_account_and_ends_its_sessions()
    {
        using var admin = await AdminAsync();
        await _api.AddUserAsync("bob");
        using var bob = await _api.SignedInAsync("bob");
        await _api.UpdateUserAsync("bob", user => user.LockoutEnd = _api.Clock.GetUtcNow().AddMinutes(10));
        var stored = await GetAsync(admin, (await _api.UserAsync("bob")).Id);

        using var reset = await admin.PostAsJsonAsync($"{LocalAccountsApi.Users}/{stored.Id}/password",
            new { password = Temporary, version = stored.Version }, TestContext.Current.CancellationToken);
        using var oldSession = await bob.GetAsync("/api/me", TestContext.Current.CancellationToken);
        using var fresh = _api.Client();
        using var signIn = await LocalAccountsApi.SignInAsync(fresh, "bob", Temporary);

        Assert.True(stored.LockedOut);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, oldSession.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, signIn.StatusCode);
    }

    [Fact]
    public async Task Non_admins_cannot_manage_users()
    {
        await _api.AddUserAsync("bob", role: "Operator");
        using var bob = await _api.SignedInAsync("bob");

        using var list = await bob.GetAsync(LocalAccountsApi.Users, TestContext.Current.CancellationToken);
        using var create = await bob.PostAsJsonAsync(LocalAccountsApi.Users,
            new { username = "eve", role = "Admin", password = Temporary }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(1, (await _api.AuditAsync()).Count(entry => entry.Action == "auth.sign-in.succeeded"));
        Assert.DoesNotContain(await _api.AuditAsync(), entry => entry.Action == "user.created");
    }

    [Fact]
    public async Task Changes_without_the_antiforgery_header_are_rejected()
    {
        using var admin = await AdminAsync();
        admin.DefaultRequestHeaders.Remove(AdoPulse.Api.Security.AntiforgeryHeader.Name);

        using var create = await admin.PostAsJsonAsync(LocalAccountsApi.Users,
            new { username = "bob", role = "Viewer", password = Temporary }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
        Assert.DoesNotContain(await _api.AuditAsync(), entry => entry.Action == "user.created");
    }
}
