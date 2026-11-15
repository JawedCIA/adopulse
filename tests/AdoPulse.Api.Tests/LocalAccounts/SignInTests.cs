using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdoPulse.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Tests.LocalAccounts;

[Trait("Category", "Integration")]
public sealed class SignInTests : IDisposable
{
    private readonly CountingHasher _hasher = new();
    private readonly LocalAccountsApi _api;

    public SignInTests()
    {
        _api = new LocalAccountsApi(services: services => services.AddSingleton<IPasswordHasher<AppUser>>(_hasher));
    }

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task The_right_password_returns_204_and_a_session_that_reaches_the_api()
    {
        await _api.AddUserAsync("alice", role: "Operator");
        using var client = _api.Client();

        using var response = await LocalAccountsApi.SignInAsync(client, "alice");
        var me = await client.GetFromJsonAsync<JsonElement>("/api/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("alice", me.GetProperty("name").GetString());
        Assert.Equal(["Viewer", "Operator"], me.GetProperty("roles").EnumerateArray().Select(role => role.GetString()));
        Assert.False(me.GetProperty("mustChangePassword").GetBoolean());
        Assert.True(me.GetProperty("canSignOut").GetBoolean());
    }

    [Fact]
    public async Task Usernames_match_regardless_of_case()
    {
        await _api.AddUserAsync("alice");
        using var client = _api.Client();

        using var response = await LocalAccountsApi.SignInAsync(client, "ALICE");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_wrong_disabled_and_locked_all_get_the_same_401()
    {
        await _api.AddUserAsync("alice");
        await _api.AddUserAsync("bob", enabled: false);
        await _api.AddUserAsync("carol");
        await _api.UpdateUserAsync("carol", user => user.LockoutEnd = _api.Clock.GetUtcNow().AddMinutes(10));
        using var client = _api.Client();

        var bodies = new List<string>();
        foreach (var (username, password) in new[]
        {
            ("nobody", LocalAccountsApi.Password),
            ("alice", "a wrong password value"),
            ("bob", LocalAccountsApi.Password),
            ("carol", LocalAccountsApi.Password),
            ("not a valid name!", LocalAccountsApi.Password),
        })
        {
            using var response = await LocalAccountsApi.SignInAsync(client, username, password);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.False(response.Headers.Contains("Set-Cookie"));
            bodies.Add(WithoutTraceId(await TestApi.BodyAsync(response)));
        }

        Assert.Single(bodies.Distinct());
        Assert.Contains("Username or password is incorrect", bodies[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_user_still_costs_one_hash()
    {
        using var client = _api.Client();

        using var response = await LocalAccountsApi.SignInAsync(client, "nobody");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(1, _hasher.Verifications);
    }

    [Fact]
    public async Task Five_failures_in_a_row_lock_the_account_for_15_minutes()
    {
        await _api.AddUserAsync("alice");
        using var client = _api.Client();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var wrong = await LocalAccountsApi.SignInAsync(client, "alice", "a wrong password value");
        }

        using var whileLocked = await LocalAccountsApi.SignInAsync(client, "alice");
        _api.Clock.Advance(TimeSpan.FromMinutes(14));
        using var stillLocked = await LocalAccountsApi.SignInAsync(client, "alice");
        _api.Clock.Advance(TimeSpan.FromMinutes(1));
        using var afterLockout = await LocalAccountsApi.SignInAsync(client, "alice");

        Assert.Equal(HttpStatusCode.Unauthorized, whileLocked.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, stillLocked.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, afterLockout.StatusCode);
    }

    [Fact]
    public async Task Four_failures_do_not_lock_and_a_success_resets_the_count()
    {
        await _api.AddUserAsync("alice");
        using var client = _api.Client();
        for (var attempt = 0; attempt < 4; attempt++)
        {
            using var wrong = await LocalAccountsApi.SignInAsync(client, "alice", "a wrong password value");
        }
        using var success = await LocalAccountsApi.SignInAsync(client, "alice");
        for (var attempt = 0; attempt < 4; attempt++)
        {
            using var wrong = await LocalAccountsApi.SignInAsync(client, "alice", "a wrong password value");
        }

        using var again = await LocalAccountsApi.SignInAsync(client, "alice");

        Assert.Equal(HttpStatusCode.NoContent, success.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
    }

    [Fact]
    public async Task The_lockout_threshold_and_duration_are_configurable()
    {
        using var api = new LocalAccountsApi(new Dictionary<string, string?>
        {
            ["Auth:LocalAccounts:MaxFailedSignIns"] = "2",
            ["Auth:LocalAccounts:LockoutMinutes"] = "60",
        });
        await api.AddUserAsync("alice");
        using var client = api.Client();
        using (await LocalAccountsApi.SignInAsync(client, "alice", "a wrong password value"))
        using (await LocalAccountsApi.SignInAsync(client, "alice", "a wrong password value"))
        {
        }

        api.Clock.Advance(TimeSpan.FromMinutes(59));
        using var locked = await LocalAccountsApi.SignInAsync(client, "alice");
        api.Clock.Advance(TimeSpan.FromMinutes(1));
        using var released = await LocalAccountsApi.SignInAsync(client, "alice");

        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, released.StatusCode);
    }

    [Fact]
    public async Task Old_password_hashes_are_upgraded_on_sign_in()
    {
        var legacy = new PasswordHasher<AppUser>(Options.Create(new PasswordHasherOptions
        {
            CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV2,
        }));
        await _api.AddUserAsync("alice", hasher: legacy);
        var before = (await _api.UserAsync("alice")).PasswordHash;
        using var client = _api.Client();

        using var response = await LocalAccountsApi.SignInAsync(client, "alice");
        var after = (await _api.UserAsync("alice")).PasswordHash;

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0x00, Convert.FromBase64String(before)[0]);
        Assert.Equal(0x01, Convert.FromBase64String(after)[0]);
    }

    [Fact]
    public async Task Sign_in_needs_the_antiforgery_header()
    {
        await _api.AddUserAsync("alice");
        using var client = _api.Client();
        client.DefaultRequestHeaders.Remove(AdoPulse.Api.Security.AntiforgeryHeader.Name);

        using var response = await LocalAccountsApi.SignInAsync(client, "alice");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Requests_without_a_session_get_a_sign_in_required_problem_not_a_redirect()
    {
        using var client = _api.Client();

        using var response = await client.GetAsync("/api/me", TestContext.Current.CancellationToken);
        var problem = JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Equal("urn:adopulse:problem:sign-in-required", problem.GetProperty("type").GetString());
    }

    [Fact]
    public async Task Signed_in_users_without_the_role_get_a_403_problem_not_a_redirect()
    {
        await _api.AddUserAsync("alice", role: "Viewer");
        using var client = await _api.SignedInAsync("alice");

        using var response = await client.GetAsync(LocalAccountsApi.Users, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    /// <summary>The body without its per-request traceId, so the rest can be compared exactly.</summary>
    private static string WithoutTraceId(string body)
    {
        var problem = System.Text.Json.Nodes.JsonNode.Parse(body)!.AsObject();
        Assert.True(problem.Remove("traceId"));
        return problem.ToJsonString();
    }

    /// <summary>The real hasher, counting how often a password is checked.</summary>
    private sealed class CountingHasher : IPasswordHasher<AppUser>
    {
        private readonly PasswordHasher<AppUser> _inner = new();

        public int Verifications { get; private set; }

        public string HashPassword(AppUser user, string password) => _inner.HashPassword(user, password);

        public PasswordVerificationResult VerifyHashedPassword(AppUser user, string hashedPassword, string providedPassword)
        {
            Verifications++;
            return _inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }
}
