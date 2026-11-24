using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AdoPulse.Api.Tests.LocalAccounts;

[Trait("Category", "Integration")]
public sealed class AuditAndLimitsTests : IDisposable
{
    private const string Sentinel = "sentinel-password-value-7c41";
    private const string SecondSentinel = "second-sentinel-password-9d02";

    private readonly CapturingLogger _logs = new();
    private readonly LocalAccountsApi _api;

    public AuditAndLimitsTests()
    {
        _api = new LocalAccountsApi(services: services =>
        {
            services.AddSingleton<ILoggerProvider>(_logs);
            services.Configure<LoggerFilterOptions>(filter =>
            {
                filter.Rules.Clear();
                filter.MinLevel = LogLevel.Trace;
            });
        });
    }

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task Sign_in_has_its_own_limit_per_client_ip()
    {
        using var client = _api.Client();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            using var allowed = await LocalAccountsApi.SignInAsync(client, "nobody");
            Assert.Equal(HttpStatusCode.Unauthorized, allowed.StatusCode);
        }

        using var limited = await LocalAccountsApi.SignInAsync(client, "nobody");
        using var otherEndpoint = await client.GetAsync("/api/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.Contains("Retry-After"));
        Assert.Equal(HttpStatusCode.Unauthorized, otherEndpoint.StatusCode);
    }

    [Fact]
    public async Task The_sign_in_limit_is_configurable()
    {
        using var api = new LocalAccountsApi(new Dictionary<string, string?> { ["Auth:LocalAccounts:SignInPermitLimit"] = "2" });
        using var client = api.Client();
        using (await LocalAccountsApi.SignInAsync(client, "nobody"))
        using (await LocalAccountsApi.SignInAsync(client, "nobody"))
        {
        }

        using var limited = await LocalAccountsApi.SignInAsync(client, "nobody");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public async Task Sign_ins_lockouts_and_sign_outs_are_audited_with_the_client_ip()
    {
        var alice = await _api.AddUserAsync("alice", password: Sentinel);
        await _api.UpdateUserAsync("alice", user => user.FailedSignInCount = 4);
        using var client = _api.Client();

        using (await LocalAccountsApi.SignInAsync(client, "alice", "a wrong password value"))
        {
        }
        _api.Clock.Advance(TimeSpan.FromMinutes(15));
        using (await LocalAccountsApi.SignInAsync(client, "alice", Sentinel))
        using (await client.PostAsync(LocalAccountsApi.SignOut, content: null, TestContext.Current.CancellationToken))
        {
        }
        var audit = await _api.AuditAsync();

        Assert.Equal(
            ["auth.sign-in.failed", "auth.locked-out", "auth.sign-in.succeeded", "auth.signed-out"],
            audit.Select(entry => entry.Action));
        Assert.All(audit, entry =>
        {
            Assert.Equal(ApiFactory.ClientAddress.ToString(), entry.ClientIp);
            Assert.Equal(alice.Id.ToString(), entry.TargetId);
        });
        Assert.Equal(["anonymous", "anonymous", "alice", "alice"], audit.Select(entry => entry.Actor));
    }

    [Fact]
    public async Task A_failed_attempt_for_an_unknown_name_never_records_the_name()
    {
        using var client = _api.Client();

        using (await LocalAccountsApi.SignInAsync(client, Sentinel, "anything at all"))
        {
        }
        var entry = Assert.Single(await _api.AuditAsync());

        Assert.Equal("auth.sign-in.failed", entry.Action);
        Assert.Equal("anonymous", entry.Actor);
        Assert.Null(entry.TargetId);
        Assert.DoesNotContain(Sentinel, $"{entry.Actor} {entry.TargetId} {entry.Details}", StringComparison.Ordinal);
    }

    [Fact]
    public async Task User_changes_are_audited_by_the_admin_who_made_them()
    {
        await _api.AddUserAsync("root", role: "Admin");
        using var admin = await _api.SignedInAsync("root");

        using var create = await admin.PostAsJsonAsync(LocalAccountsApi.Users,
            new { username = "bob", role = "Viewer", password = "a temporary passphrase" }, TestContext.Current.CancellationToken);
        var bob = (await create.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(TestContext.Current.CancellationToken));
        var id = bob.GetProperty("id").GetGuid();
        using var update = await admin.PutAsJsonAsync($"{LocalAccountsApi.Users}/{id}",
            new { role = "Operator", enabled = true, version = bob.GetProperty("version").GetGuid() }, TestContext.Current.CancellationToken);
        var updated = await update.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(TestContext.Current.CancellationToken);
        using var reset = await admin.PostAsJsonAsync($"{LocalAccountsApi.Users}/{id}/password",
            new { password = "another temporary one", version = updated.GetProperty("version").GetGuid() }, TestContext.Current.CancellationToken);
        var afterReset = await reset.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(TestContext.Current.CancellationToken);
        using var delete = await admin.DeleteAsync($"{LocalAccountsApi.Users}/{id}?version={afterReset.GetProperty("version").GetGuid()}",
            TestContext.Current.CancellationToken);

        var changes = (await _api.AuditAsync()).Where(entry => entry.Action.StartsWith("user.", StringComparison.Ordinal)).ToList();

        Assert.Equal(["user.created", "user.updated", "user.password.reset", "user.deleted"], changes.Select(entry => entry.Action));
        Assert.All(changes, entry =>
        {
            Assert.Equal("root", entry.Actor);
            Assert.Equal(id.ToString(), entry.TargetId);
            Assert.Equal(ApiFactory.ClientAddress.ToString(), entry.ClientIp);
        });
        Assert.Equal("role: Viewer to Operator", changes[1].Details);
    }

    [Fact]
    public async Task Passwords_never_reach_logs_responses_or_the_audit_log()
    {
        await _api.AddUserAsync("root", role: "Admin");
        using var admin = await _api.SignedInAsync("root");
        var responses = new List<string>();
        async Task Record(Task<HttpResponseMessage> call)
        {
            using var response = await call;
            responses.Add(await TestApi.BodyAsync(response));
            responses.Add(string.Join('\n', response.Headers.Select(header => $"{header.Key}: {string.Join(',', header.Value)}")));
        }

        // Admin creates a user with the sentinel, then resets it to the second sentinel.
        await Record(admin.PostAsJsonAsync(LocalAccountsApi.Users, new { username = "bob", role = "Viewer", password = Sentinel },
            TestContext.Current.CancellationToken));
        await Record(admin.PostAsJsonAsync(LocalAccountsApi.Users, new { username = "x y", role = "Viewer", password = Sentinel },
            TestContext.Current.CancellationToken));
        var bob = await _api.UserAsync("bob");
        await Record(admin.PostAsJsonAsync($"{LocalAccountsApi.Users}/{bob.Id}/password", new { password = SecondSentinel, version = bob.Version },
            TestContext.Current.CancellationToken));

        // Bob fails, succeeds, then changes the password (once rejected, once accepted).
        using var client = _api.Client();
        await Record(LocalAccountsApi.SignInAsync(client, "bob", Sentinel));
        await Record(LocalAccountsApi.SignInAsync(client, Sentinel, Sentinel));
        await Record(LocalAccountsApi.SignInAsync(client, "bob", SecondSentinel));
        await Record(client.PostAsJsonAsync(LocalAccountsApi.ChangePassword,
            new { currentPassword = Sentinel, newPassword = Sentinel }, TestContext.Current.CancellationToken));
        await Record(client.PostAsJsonAsync(LocalAccountsApi.ChangePassword,
            new { currentPassword = SecondSentinel, newPassword = Sentinel }, TestContext.Current.CancellationToken));
        var audit = await _api.AuditAsync();

        var messages = _logs.Messages;

        Assert.NotEmpty(messages);
        foreach (var secret in new[] { Sentinel, SecondSentinel })
        {
            Assert.DoesNotContain(messages, message => message.Contains(secret, StringComparison.Ordinal));
            Assert.DoesNotContain(responses, response => response.Contains(secret, StringComparison.Ordinal));
            Assert.DoesNotContain(audit, entry =>
                $"{entry.Actor} {entry.TargetId} {entry.Details}".Contains(secret, StringComparison.Ordinal));
        }
        Assert.Contains(audit, entry => entry.Action == "user.password.changed");
    }
}
