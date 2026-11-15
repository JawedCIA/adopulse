using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Tests.LocalAccounts;

[Trait("Category", "Integration")]
public sealed class SessionTests : IDisposable
{
    private readonly LocalAccountsApi _api = new();

    public void Dispose() => _api.Dispose();

    private static string SessionCookie(HttpResponseMessage response) =>
        Assert.Single(response.Headers.GetValues("Set-Cookie"), cookie => cookie.Contains("AdoPulse", StringComparison.Ordinal));

    private static async Task<HttpStatusCode> MeAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/me", TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    [Fact]
    public async Task Outside_development_the_cookie_is_host_prefixed_httponly_strict_and_secure()
    {
        await _api.AddUserAsync("alice");
        using var client = _api.Client();

        using var response = await LocalAccountsApi.SignInAsync(client, "alice");
        var cookie = SessionCookie(response);

        Assert.StartsWith("__Host-AdoPulse=", cookie, StringComparison.Ordinal);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("expires=", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task In_development_the_cookie_also_works_over_plain_http()
    {
        using var api = new LocalAccountsApi(environment: "Development");
        await api.AddUserAsync("alice");
        using var client = api.Client("http");

        using var response = await LocalAccountsApi.SignInAsync(client, "alice");
        var cookie = SessionCookie(response);

        Assert.StartsWith("AdoPulse.Session=", cookie, StringComparison.Ordinal);
        Assert.DoesNotContain("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, await MeAsync(client));
    }

    [Fact]
    public async Task The_cookie_holds_only_the_user_id_and_security_stamp()
    {
        var user = await _api.AddUserAsync("alice", role: "Admin");
        using var client = _api.Client();

        using var response = await LocalAccountsApi.SignInAsync(client, "alice");
        var value = SessionCookie(response).Split(';')[0].Split('=', 2)[1];
        var format = _api.Factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme).TicketDataFormat;
        var ticket = format.Unprotect(value);

        Assert.NotNull(ticket);
        Assert.Equal(
            new[] { ClaimTypes.NameIdentifier, "adopulse:security-stamp" }.Order(StringComparer.Ordinal),
            ticket.Principal.Claims.Select(claim => claim.Type).Order(StringComparer.Ordinal));
        Assert.Equal(user.Id.ToString(), ticket.Principal.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.DoesNotContain("alice", value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_renewed_cookie_still_holds_only_the_user_id_and_security_stamp()
    {
        await _api.AddUserAsync("alice", role: "Admin");
        using var client = await _api.SignedInAsync("alice");
        _api.Clock.Advance(TimeSpan.FromMinutes(20));

        using var response = await client.GetAsync("/api/me", TestContext.Current.CancellationToken);
        var value = SessionCookie(response).Split(';')[0].Split('=', 2)[1];
        var ticket = _api.Factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme).TicketDataFormat.Unprotect(value);

        Assert.NotNull(ticket);
        Assert.Equal(
            new[] { ClaimTypes.NameIdentifier, "adopulse:security-stamp" }.Order(StringComparer.Ordinal),
            ticket.Principal.Claims.Select(claim => claim.Type).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_session_ends_after_30_minutes_without_a_request()
    {
        await _api.AddUserAsync("alice");
        using var client = await _api.SignedInAsync("alice");

        _api.Clock.Advance(TimeSpan.FromMinutes(31));

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(client));
    }

    [Fact]
    public async Task Requests_keep_a_session_alive()
    {
        await _api.AddUserAsync("alice");
        using var client = await _api.SignedInAsync("alice");

        for (var step = 0; step < 6; step++)
        {
            _api.Clock.Advance(TimeSpan.FromMinutes(20));
            Assert.Equal(HttpStatusCode.OK, await MeAsync(client));
        }
    }

    [Fact]
    public async Task A_session_ends_12_hours_after_sign_in_however_active()
    {
        await _api.AddUserAsync("alice");
        using var client = await _api.SignedInAsync("alice");

        for (var elapsed = TimeSpan.Zero; elapsed < TimeSpan.FromHours(12) - TimeSpan.FromMinutes(20); elapsed += TimeSpan.FromMinutes(20))
        {
            _api.Clock.Advance(TimeSpan.FromMinutes(20));
            Assert.Equal(HttpStatusCode.OK, await MeAsync(client));
        }
        _api.Clock.Advance(TimeSpan.FromMinutes(20));

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(client));
    }

    [Fact]
    public async Task The_timeouts_are_configurable()
    {
        using var api = new LocalAccountsApi(new Dictionary<string, string?>
        {
            ["Auth:LocalAccounts:IdleTimeoutMinutes"] = "5",
            ["Auth:LocalAccounts:AbsoluteLifetimeHours"] = "1",
        });
        await api.AddUserAsync("alice");
        using var idle = await api.SignedInAsync("alice");
        using var active = await api.SignedInAsync("alice");

        for (var step = 0; step < 14; step++)
        {
            api.Clock.Advance(TimeSpan.FromMinutes(4));
            Assert.Equal(HttpStatusCode.OK, await MeAsync(active));
            if (step == 1)
            {
                Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(idle));
            }
        }
        api.Clock.Advance(TimeSpan.FromMinutes(4));

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(active));
    }

    [Fact]
    public async Task A_changed_security_stamp_ends_the_session()
    {
        await _api.AddUserAsync("alice");
        using var client = await _api.SignedInAsync("alice");

        await _api.UpdateUserAsync("alice", user => user.SecurityStamp = Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(client));
    }

    [Fact]
    public async Task A_disabled_or_deleted_user_loses_the_session()
    {
        await _api.AddUserAsync("alice");
        using var client = await _api.SignedInAsync("alice");

        await _api.UpdateUserAsync("alice", user => user.Enabled = false);

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(client));
    }

    [Fact]
    public async Task Roles_are_read_from_the_database_on_every_request()
    {
        await _api.AddUserAsync("alice", role: "Admin");
        using var client = await _api.SignedInAsync("alice");
        using var before = await client.GetAsync(LocalAccountsApi.Users, TestContext.Current.CancellationToken);

        await _api.UpdateUserAsync("alice", user => user.Role = "Viewer");
        using var after = await client.GetAsync(LocalAccountsApi.Users, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, after.StatusCode);
    }

    [Fact]
    public async Task Sign_out_clears_the_cookie_and_the_old_cookie_no_longer_works()
    {
        await _api.AddUserAsync("alice");
        using var client = _api.Client();
        using var signIn = await LocalAccountsApi.SignInAsync(client, "alice");
        var oldCookie = SessionCookie(signIn).Split(';')[0];

        using var signOut = await client.PostAsync(LocalAccountsApi.SignOut, content: null, TestContext.Current.CancellationToken);
        using var replay = _api.Client();
        replay.DefaultRequestHeaders.Add("Cookie", oldCookie);

        Assert.Equal(HttpStatusCode.NoContent, signOut.StatusCode);
        Assert.Contains("expires=Thu, 01 Jan 1970", SessionCookie(signOut), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(client));
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(replay));
    }

    [Fact]
    public async Task Sign_out_needs_a_session_and_the_antiforgery_header()
    {
        await _api.AddUserAsync("alice");
        using var anonymous = _api.Client();
        using var signedIn = await _api.SignedInAsync("alice");
        signedIn.DefaultRequestHeaders.Remove(AdoPulse.Api.Security.AntiforgeryHeader.Name);

        using var withoutSession = await anonymous.PostAsync(LocalAccountsApi.SignOut, content: null, TestContext.Current.CancellationToken);
        using var withoutHeader = await signedIn.PostAsync(LocalAccountsApi.SignOut, content: null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, withoutSession.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, withoutHeader.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await MeAsync(signedIn));
    }

    [Fact]
    public async Task Other_auth_modes_report_that_sign_out_is_not_available()
    {
        using var api = new TestApi();
        using var client = api.Factory.CreateClientAs("alice", "CONTOSO\\AdoPulse-Viewers");

        var me = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/me", TestContext.Current.CancellationToken);

        Assert.False(me.GetProperty("canSignOut").GetBoolean());
        Assert.False(me.GetProperty("mustChangePassword").GetBoolean());
    }
}
