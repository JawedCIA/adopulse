using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace AdoPulse.Api.Tests.LocalAccounts;

[Trait("Category", "Integration")]
public sealed class PasswordChangeTests : IDisposable
{
    private const string NewPassword = "a brand new passphrase";

    private readonly LocalAccountsApi _api = new();

    public void Dispose() => _api.Dispose();

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient client, string currentPassword, string newPassword) =>
        client.PostAsJsonAsync(LocalAccountsApi.ChangePassword, new { currentPassword, newPassword }, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Until_the_password_is_changed_only_me_password_and_sign_out_work()
    {
        await _api.AddUserAsync("alice", role: "Admin", mustChangePassword: true);
        using var client = await _api.SignedInAsync("alice");

        var me = await client.GetFromJsonAsync<JsonElement>("/api/me", TestContext.Current.CancellationToken);
        using var connections = await client.GetAsync("/api/connections", TestContext.Current.CancellationToken);
        using var users = await client.GetAsync(LocalAccountsApi.Users, TestContext.Current.CancellationToken);

        Assert.True(me.GetProperty("mustChangePassword").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, connections.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, users.StatusCode);
        Assert.Equal("urn:adopulse:problem:password-change-required",
            JsonDocument.Parse(await TestApi.BodyAsync(connections)).RootElement.GetProperty("type").GetString());
    }

    [Fact]
    public async Task Changing_the_password_clears_the_requirement_and_keeps_this_session()
    {
        await _api.AddUserAsync("alice", role: "Admin", mustChangePassword: true);
        using var client = await _api.SignedInAsync("alice");

        using var change = await ChangeAsync(client, LocalAccountsApi.Password, NewPassword);
        using var connections = await client.GetAsync("/api/connections", TestContext.Current.CancellationToken);
        using var fresh = _api.Client();
        using var oldPassword = await LocalAccountsApi.SignInAsync(fresh, "alice");
        using var newPassword = await LocalAccountsApi.SignInAsync(fresh, "alice", NewPassword);

        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);
        Assert.Equal(HttpStatusCode.OK, connections.StatusCode);
        Assert.False((await _api.UserAsync("alice")).MustChangePassword);
        Assert.Equal(HttpStatusCode.Unauthorized, oldPassword.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, newPassword.StatusCode);
    }

    [Fact]
    public async Task Changing_the_password_ends_the_users_other_sessions()
    {
        await _api.AddUserAsync("alice");
        using var first = await _api.SignedInAsync("alice");
        using var second = await _api.SignedInAsync("alice");

        using var change = await ChangeAsync(first, LocalAccountsApi.Password, NewPassword);
        using var firstMe = await first.GetAsync("/api/me", TestContext.Current.CancellationToken);
        using var secondMe = await second.GetAsync("/api/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);
        Assert.Equal(HttpStatusCode.OK, firstMe.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, secondMe.StatusCode);
    }

    [Fact]
    public async Task The_current_password_must_be_right()
    {
        await _api.AddUserAsync("alice");
        using var client = await _api.SignedInAsync("alice");
        var stamp = (await _api.UserAsync("alice")).SecurityStamp;

        using var response = await ChangeAsync(client, "not the current one", NewPassword);
        var errors = JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement.GetProperty("errors");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(errors.TryGetProperty("currentPassword", out _));
        Assert.Equal(stamp, (await _api.UserAsync("alice")).SecurityStamp);
    }

    [Fact]
    public async Task The_new_password_must_follow_the_rules()
    {
        await _api.AddUserAsync("alice");
        using var client = await _api.SignedInAsync("alice");

        using var response = await ChangeAsync(client, LocalAccountsApi.Password, "short");
        var body = await TestApi.BodyAsync(response);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(JsonDocument.Parse(body).RootElement.GetProperty("errors").TryGetProperty("newPassword", out _));
        Assert.DoesNotContain("short\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_new_password_must_differ_from_the_current_one()
    {
        await _api.AddUserAsync("alice", mustChangePassword: true);
        using var client = await _api.SignedInAsync("alice");

        using var response = await ChangeAsync(client, LocalAccountsApi.Password, LocalAccountsApi.Password);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await _api.UserAsync("alice")).MustChangePassword);
    }

    [Fact]
    public async Task Wrong_current_passwords_count_toward_the_lockout_and_end_the_session()
    {
        await _api.AddUserAsync("alice");
        using var client = await _api.SignedInAsync("alice");
        for (var attempt = 0; attempt < 4; attempt++)
        {
            using var wrong = await ChangeAsync(client, "not the current one", NewPassword);
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        }
        using var stillSignedIn = await client.GetAsync("/api/me", TestContext.Current.CancellationToken);

        using var fifth = await ChangeAsync(client, "not the current one", NewPassword);
        using var afterLockout = await client.GetAsync("/api/me", TestContext.Current.CancellationToken);
        using var fresh = _api.Client();
        using var signInWhileLocked = await LocalAccountsApi.SignInAsync(fresh, "alice");
        var audit = await _api.AuditAsync();

        Assert.Equal(HttpStatusCode.OK, stillSignedIn.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, fifth.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, afterLockout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, signInWhileLocked.StatusCode);
        Assert.Equal(5, audit.Count(entry => entry.Action == "user.password.change-failed"));
        Assert.Contains(audit, entry => entry.Action == "auth.locked-out");
    }

    [Fact]
    public async Task A_right_current_password_resets_the_failure_count()
    {
        await _api.AddUserAsync("alice");
        using var client = await _api.SignedInAsync("alice");
        for (var attempt = 0; attempt < 4; attempt++)
        {
            using var wrong = await ChangeAsync(client, "not the current one", NewPassword);
        }

        using var right = await ChangeAsync(client, LocalAccountsApi.Password, NewPassword);

        Assert.Equal(HttpStatusCode.NoContent, right.StatusCode);
        Assert.Equal(0, (await _api.UserAsync("alice")).FailedSignInCount);
    }

    [Fact]
    public async Task Password_changes_share_the_sign_in_rate_limit()
    {
        using var api = new LocalAccountsApi(new Dictionary<string, string?>
        {
            ["Auth:LocalAccounts:SignInPermitLimit"] = "3",
            ["Auth:LocalAccounts:MaxFailedSignIns"] = "100",
        });
        await api.AddUserAsync("alice");
        using var client = await api.SignedInAsync("alice");
        using (await ChangeAsync(client, "not the current one", NewPassword))
        using (await ChangeAsync(client, "not the current one", NewPassword))
        {
        }

        using var limited = await ChangeAsync(client, "not the current one", NewPassword);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }
}
