using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdoPulse.Api.Security;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Alerting;

/// <summary>F-061 criteria 1, 3, 4, 5, and 6: the alert list, acknowledging, the rules, and the destinations' settings.</summary>
[Trait("Category", "Integration")]
public sealed class AlertEndpointTests : IDisposable
{
    private const string Operators = "CONTOSO\\AdoPulse-Operators";
    private const string SmtpPassword = "example-smtp-password-sentinel";
    private const string WebhookSecret = "example-webhook-secret-sentinel";
    private static readonly DateTimeOffset _now = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] _one = ["DefaultCollection"];

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));

    public void Dispose() => _api.Dispose();

    private HttpClient Viewer() => _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

    private HttpClient Operator()
    {
        var client = _api.Factory.CreateClientAs("olga", Operators);
        client.DefaultRequestHeaders.Add(AntiforgeryHeader.Name, AntiforgeryHeader.Value);
        return client;
    }

    private async Task<Guid> ProfileAsync()
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, new
        {
            name = "Prod ADO",
            kind = "Server",
            baseUrl = "https://ado.example.local/tfs",
            collections = _one,
            apiVersion = "7.0",
            authMode = "Pat",
            secret = "example-pat-for-tests-only",
        });
        return profile.Id;
    }

    private async Task<List<Alert>> SeedAsync(Guid profile)
    {
        var alerts = new List<Alert>
        {
            new() { ProfileId = profile, Condition = AlertConditions.IdleAgents, SubjectKey = "c/1", Subject = "Linux", Summary = "Linux: 0 of 6 agents idle", OpenedAt = _now.AddMinutes(-30) },
            new() { ProfileId = profile, Condition = AlertConditions.FailedRuns, SubjectKey = "", Subject = "Pipeline runs", Summary = "2 failed runs in the last hour", OpenedAt = _now.AddMinutes(-20), AcknowledgedAt = _now.AddMinutes(-10), AcknowledgedBy = "olga" },
            new() { ProfileId = profile, Condition = AlertConditions.Platform, SubjectKey = "", Subject = "Azure DevOps", Summary = "Azure DevOps is down", OpenedAt = _now.AddDays(-2), ResolvedAt = _now.AddDays(-2).AddHours(1) },
            new() { ProfileId = profile, Condition = AlertConditions.Platform, SubjectKey = "", Subject = "Azure DevOps", Summary = "Azure DevOps is down", OpenedAt = _now.AddDays(-20), ResolvedAt = _now.AddDays(-20).AddHours(1) },
        };
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        db.Alerts.AddRange(alerts);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.AlertNotifications.Add(new AlertNotification { AlertId = alerts[0].Id, Channel = "email", Event = "opened", At = _now.AddMinutes(-30), Outcome = "dropped" });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return alerts;
    }

    private static async Task<JsonElement> GetAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        var text = await TestApi.BodyAsync(response);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private async Task<AuditEntry> AuditAsync(string action)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().AuditEntries
            .SingleAsync(entry => entry.Action == action, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Viewers_list_open_acknowledged_and_recently_resolved_alerts_with_the_open_and_dropped_counts()
    {
        var profile = await ProfileAsync();
        await SeedAsync(profile);
        using var viewer = Viewer();

        var all = await GetAsync(viewer, $"/api/alerts?connectionId={profile}");
        var open = await GetAsync(viewer, $"/api/alerts?connectionId={profile}&state=open");

        Assert.Equal([("Linux", "open"), ("Pipeline runs", "acknowledged"), ("Azure DevOps", "resolved")],
            all.GetProperty("alerts").EnumerateArray().Select(alert => (alert.GetProperty("subject").GetString(), alert.GetProperty("state").GetString())));
        Assert.Equal((1, 1, 1), (all.GetProperty("open").GetInt32(), all.GetProperty("acknowledged").GetInt32(), all.GetProperty("droppedLastDay").GetInt32()));
        var first = all.GetProperty("alerts")[0];
        Assert.Equal(("No idle agent in a pool", "Linux: 0 of 6 agents idle"), (first.GetProperty("rule").GetString(), first.GetProperty("summary").GetString()));
        Assert.Equal(["Linux"], open.GetProperty("alerts").EnumerateArray().Select(alert => alert.GetProperty("subject").GetString()));
        using var bad = await viewer.GetAsync($"/api/alerts?connectionId={profile}&state=sleeping", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Operators_acknowledge_an_open_alert_with_a_note_and_an_audit_entry_and_viewers_cannot()
    {
        var profile = await ProfileAsync();
        var alerts = await SeedAsync(profile);
        using var viewer = Viewer();
        var viewerWithHeader = Viewer();
        viewerWithHeader.DefaultRequestHeaders.Add(AntiforgeryHeader.Name, AntiforgeryHeader.Value);
        using var operatorClient = Operator();

        using var refused = await viewerWithHeader.PostAsJsonAsync($"/api/alerts/{alerts[0].Id}/acknowledge?connectionId={profile}", new { note = "on it" },
            TestContext.Current.CancellationToken);
        using var done = await operatorClient.PostAsJsonAsync($"/api/alerts/{alerts[0].Id}/acknowledge?connectionId={profile}", new { note = "Looking into the Linux pool." },
            TestContext.Current.CancellationToken);
        using var again = await operatorClient.PostAsJsonAsync($"/api/alerts/{alerts[0].Id}/acknowledge?connectionId={profile}", new { note = "" },
            TestContext.Current.CancellationToken);
        using var resolved = await operatorClient.PostAsJsonAsync($"/api/alerts/{alerts[2].Id}/acknowledge?connectionId={profile}", new { note = "" },
            TestContext.Current.CancellationToken);
        using var unknown = await operatorClient.PostAsJsonAsync($"/api/alerts/999999/acknowledge?connectionId={profile}", new { note = "" },
            TestContext.Current.CancellationToken);
        viewerWithHeader.Dispose();

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.Conflict, HttpStatusCode.NotFound),
            (refused.StatusCode, done.StatusCode, again.StatusCode, resolved.StatusCode, unknown.StatusCode));
        var alert = (await GetAsync(viewer, $"/api/alerts?connectionId={profile}")).GetProperty("alerts").EnumerateArray()
            .Single(candidate => candidate.GetProperty("subject").GetString() == "Linux");
        Assert.Equal(("acknowledged", "olga", "Looking into the Linux pool."),
            (alert.GetProperty("state").GetString(), alert.GetProperty("acknowledgedBy").GetString(), alert.GetProperty("note").GetString()));
        Assert.Equal(alerts[0].Id.ToString(System.Globalization.CultureInfo.InvariantCulture), (await AuditAsync("alert.acknowledge")).TargetId);
    }

    [Fact]
    public async Task Admins_read_and_change_the_rules_with_their_defaults_a_version_validation_and_an_audit_entry()
    {
        var profile = await ProfileAsync();
        using var admin = _api.AdminClient();

        var before = await GetAsync(admin, $"/api/admin/alerts/rules?connectionId={profile}");
        var rules = before.GetProperty("rules").EnumerateArray().ToList();
        Assert.Equal(7, rules.Count);
        var wait = rules.Single(rule => rule.GetProperty("condition").GetString() == AlertConditions.WaitP95);
        Assert.Equal((true, 5.0, "minutes", true, false), (wait.GetProperty("enabled").GetBoolean(), wait.GetProperty("threshold").GetDouble(),
            wait.GetProperty("thresholdUnit").GetString(), wait.GetProperty("inApp").GetBoolean(), wait.GetProperty("email").GetBoolean()));
        object Rule(string condition, double? threshold = null, bool email = false, string? recipients = null, bool enabled = true) =>
            new { condition, enabled, threshold, inApp = true, email, webhook = false, recipients };
        var version = before.GetProperty("version").GetString();

        using var saved = await admin.PutAsJsonAsync($"/api/admin/alerts/rules?connectionId={profile}", new
        {
            version,
            rules = new[] { Rule(AlertConditions.WaitP95, 15, email: true, recipients: "ops@example.local, lead@example.local"), Rule(AlertConditions.Platform, enabled: false) },
        }, TestContext.Current.CancellationToken);
        var after = await GetAsync(admin, $"/api/admin/alerts/rules?connectionId={profile}");
        using var stale = await admin.PutAsJsonAsync($"/api/admin/alerts/rules?connectionId={profile}", new { version, rules = Array.Empty<object>() },
            TestContext.Current.CancellationToken);
        var current = after.GetProperty("version").GetString();
        async Task<HttpStatusCode> BadAsync(object rule)
        {
            using var response = await admin.PutAsJsonAsync($"/api/admin/alerts/rules?connectionId={profile}", new { version = current, rules = new[] { rule } },
                TestContext.Current.CancellationToken);
            Assert.Contains("\"rules\"", await TestApi.BodyAsync(response), StringComparison.Ordinal);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var changed = after.GetProperty("rules").EnumerateArray().Single(rule => rule.GetProperty("condition").GetString() == AlertConditions.WaitP95);
        Assert.Equal((15.0, true, "ops@example.local, lead@example.local"),
            (changed.GetProperty("threshold").GetDouble(), changed.GetProperty("email").GetBoolean(), changed.GetProperty("recipients").GetString()));
        Assert.False(after.GetProperty("rules").EnumerateArray().Single(rule => rule.GetProperty("condition").GetString() == AlertConditions.Platform).GetProperty("enabled").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, await BadAsync(Rule("weather")));
        Assert.Equal(HttpStatusCode.BadRequest, await BadAsync(Rule(AlertConditions.WaitP95, 0)));
        Assert.Equal(HttpStatusCode.BadRequest, await BadAsync(Rule(AlertConditions.Platform, 3)));
        Assert.Equal(HttpStatusCode.BadRequest, await BadAsync(Rule(AlertConditions.FailedRuns, 1, email: true)));
        Assert.Equal(HttpStatusCode.BadRequest, await BadAsync(Rule(AlertConditions.FailedRuns, 1, email: true, recipients: "not an address")));
        Assert.Contains("waitP95", (await AuditAsync("alertRules.update")).Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Admins_set_the_destinations_with_secrets_that_are_never_returned_and_plain_text_or_http_refused()
    {
        using var admin = _api.AdminClient();
        var before = await GetAsync(admin, "/api/admin/alerts/settings");
        object Settings(string? version, string tls = "startTls", string webhook = "https://hooks.example.local/adopulse", string? password = SmtpPassword, string? secret = WebhookSecret) => new
        {
            version,
            smtpHost = "mail.example.local",
            smtpPort = 587,
            smtpTls = tls,
            smtpFrom = "adopulse@example.local",
            smtpUsername = "adopulse",
            smtpPassword = password,
            webhookUrl = webhook,
            webhookSecret = secret,
            trustedCaBundlePath = (string?)null,
        };

        using var saved = await admin.PutAsJsonAsync("/api/admin/alerts/settings", Settings(before.GetProperty("version").GetString()), TestContext.Current.CancellationToken);
        var savedText = await TestApi.BodyAsync(saved);
        var after = await GetAsync(admin, "/api/admin/alerts/settings");
        using var keep = await admin.PutAsJsonAsync("/api/admin/alerts/settings", Settings(after.GetProperty("version").GetString(), password: null, secret: null),
            TestContext.Current.CancellationToken);
        var kept = await GetAsync(admin, "/api/admin/alerts/settings");
        var version = kept.GetProperty("version").GetString();
        using var plain = await admin.PutAsJsonAsync("/api/admin/alerts/settings", Settings(version, tls: "none"), TestContext.Current.CancellationToken);
        using var http = await admin.PutAsJsonAsync("/api/admin/alerts/settings", Settings(version, webhook: "http://hooks.example.local/adopulse"), TestContext.Current.CancellationToken);
        using var viewer = Viewer();
        using var hidden = await viewer.GetAsync("/api/admin/alerts/settings", TestContext.Current.CancellationToken);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.Forbidden),
            (saved.StatusCode, keep.StatusCode, plain.StatusCode, http.StatusCode, hidden.StatusCode));
        Assert.Equal((true, true, "mail.example.local"), (kept.GetProperty("hasSmtpPassword").GetBoolean(), kept.GetProperty("hasWebhookSecret").GetBoolean(),
            kept.GetProperty("smtpHost").GetString()));
        Assert.Contains("\"smtpTls\"", await TestApi.BodyAsync(plain), StringComparison.Ordinal);
        Assert.Contains("\"webhookUrl\"", await TestApi.BodyAsync(http), StringComparison.Ordinal);
        foreach (var text in new[] { savedText, after.GetRawText(), kept.GetRawText() })
        {
            Assert.DoesNotContain(SmtpPassword, text, StringComparison.Ordinal);
            Assert.DoesNotContain(WebhookSecret, text, StringComparison.Ordinal);
        }
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        var stored = await db.AlertSettings.SingleAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain(SmtpPassword, stored.SmtpProtectedPassword, StringComparison.Ordinal);
        Assert.All(await db.AuditEntries.Where(entry => entry.Action == "alertSettings.update").ToListAsync(TestContext.Current.CancellationToken),
            entry => Assert.DoesNotContain(SmtpPassword, entry.Details ?? "", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_test_email_or_webhook_says_whether_it_went_through_and_needs_an_admin()
    {
        using var admin = _api.AdminClient();
        using var viewer = Viewer();
        viewer.DefaultRequestHeaders.Add(AntiforgeryHeader.Name, AntiforgeryHeader.Value);

        // Nothing is set up yet: the test says so rather than trying.
        using var email = await admin.PostAsJsonAsync("/api/admin/alerts/test-email", new { to = "ops@example.local" }, TestContext.Current.CancellationToken);
        using var webhook = await admin.PostAsJsonAsync("/api/admin/alerts/test-webhook", new { }, TestContext.Current.CancellationToken);
        using var refused = await viewer.PostAsJsonAsync("/api/admin/alerts/test-webhook", new { }, TestContext.Current.CancellationToken);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Forbidden), (email.StatusCode, webhook.StatusCode, refused.StatusCode));
        var emailResult = JsonDocument.Parse(await TestApi.BodyAsync(email)).RootElement;
        Assert.Equal((false, "Email is not set up: enter the mail server, port, TLS mode, and sender first."),
            (emailResult.GetProperty("succeeded").GetBoolean(), emailResult.GetProperty("message").GetString()));
        Assert.False(JsonDocument.Parse(await TestApi.BodyAsync(webhook)).RootElement.GetProperty("succeeded").GetBoolean());
    }
}
