using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Data.Tests;

/// <summary>F-061: alert rules, settings, alerts, notifications, and their retention.</summary>
public sealed class AlertStorageTests
{
    private static readonly Guid _profile = Guid.Parse("4f7d2c1a-0000-0000-0000-000000000061");
    private static readonly DateTimeOffset _now = new(2026, 11, 23, 9, 0, 0, TimeSpan.Zero);

    private static Alert Open(string subjectKey = "pool-1", DateTimeOffset? resolved = null, DateTimeOffset? opened = null) => new()
    {
        ProfileId = _profile,
        Condition = AlertConditions.IdleAgents,
        SubjectKey = subjectKey,
        Subject = "Linux",
        Summary = "Linux: 0 of 6 agents idle",
        OpenedAt = opened ?? _now,
        ResolvedAt = resolved,
    };

    [Fact]
    public async Task Rules_settings_alerts_and_notifications_round_trip()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            write.AlertRules.Add(new AlertRule { ProfileId = _profile, Condition = AlertConditions.WaitP95, Threshold = 5, Email = true, Recipients = "ops@example.local" });
            write.AlertRuleSets.Add(new AlertRuleSet { ProfileId = _profile, Version = Guid.NewGuid(), UpdatedAt = _now, UpdatedBy = "alice" });
            write.AlertSettings.Add(new AlertSettings
            {
                Id = AlertSettings.SingletonId,
                SmtpHost = "mail.example.local",
                SmtpPort = 465,
                SmtpTls = "implicit",
                SmtpFrom = "adopulse@example.local",
                SmtpProtectedPassword = "protected",
                WebhookUrl = "https://hooks.example.local/adopulse",
            });
            var alert = Open();
            write.Alerts.Add(alert);
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
            write.AlertNotifications.Add(new AlertNotification { AlertId = alert.Id, Channel = "email", Event = "opened", At = _now, Outcome = "sent" });
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var rule = await read.AlertRules.SingleAsync(TestContext.Current.CancellationToken);
        var settings = await read.AlertSettings.SingleAsync(TestContext.Current.CancellationToken);
        var stored = await read.Alerts.SingleAsync(TestContext.Current.CancellationToken);
        var notification = await read.AlertNotifications.SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal((true, (double?)5, true, true, false, "ops@example.local"), (rule.Enabled, rule.Threshold, rule.InApp, rule.Email, rule.Webhook, rule.Recipients));
        Assert.Equal(("mail.example.local", 465, "implicit", "protected"), (settings.SmtpHost, settings.SmtpPort, settings.SmtpTls, settings.SmtpProtectedPassword));
        Assert.Equal(("Linux", (DateTimeOffset?)null), (stored.Subject, stored.ResolvedAt));
        Assert.Equal((stored.Id, "sent"), (notification.AlertId, notification.Outcome));
        Assert.Equal(("startTls", 587), (new AlertSettings().SmtpTls, new AlertSettings().SmtpPort));
    }

    [Fact]
    public async Task A_rule_is_stored_once_per_connection_and_condition_and_an_alert_open_once_per_subject()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var rules = database.NewContext())
        {
            rules.AlertRules.AddRange(new AlertRule { ProfileId = _profile, Condition = "platform" }, new AlertRule { ProfileId = _profile, Condition = "platform" });
            await Assert.ThrowsAsync<DbUpdateException>(() => rules.SaveChangesAsync(TestContext.Current.CancellationToken));
        }
        await using (var twice = database.NewContext())
        {
            twice.Alerts.AddRange(Open(), Open());
            await Assert.ThrowsAsync<DbUpdateException>(() => twice.SaveChangesAsync(TestContext.Current.CancellationToken));
        }

        // Resolved alerts for the same subject, and an open one beside them, are fine.
        await using var history = database.NewContext();
        history.Alerts.AddRange(Open(resolved: _now.AddHours(-2)), Open(resolved: _now.AddHours(-1)), Open(), Open("pool-2"));
        await history.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Retention_removes_alerts_resolved_before_their_window_with_their_notifications_and_keeps_open_ones()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var seed = database.NewContext())
        {
            var old = Open("a", resolved: _now.AddDays(-10), opened: _now.AddDays(-11));
            var recent = Open("b", resolved: _now.AddDays(-2), opened: _now.AddDays(-3));
            var open = Open("c", opened: _now.AddDays(-20));
            seed.Alerts.AddRange(old, recent, open);
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
            seed.AlertNotifications.AddRange(
                new AlertNotification { AlertId = old.Id, Channel = "email", Event = "opened", At = _now.AddDays(-11), Outcome = "sent" },
                new AlertNotification { AlertId = recent.Id, Channel = "email", Event = "opened", At = _now.AddDays(-3), Outcome = "sent" });
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await using var context = database.NewContext();
        var service = new RetentionService(context, new FakeClock(_now), Options.Create(new DatabaseOptions
        {
            Provider = "Sqlite",
            ConnectionString = "Data Source=:memory:",
            Retention = { AlertDays = 7 },
        }));

        var result = await service.PurgeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(90, new RetentionOptions().AlertDays);
        Assert.Equal(1, result.AlertsDeleted);
        Assert.Equal(["b", "c"], (await context.Alerts.Select(alert => alert.SubjectKey).ToListAsync(TestContext.Current.CancellationToken)).Order());
        Assert.Single(await context.AlertNotifications.ToListAsync(TestContext.Current.CancellationToken));
        var options = new DatabaseOptions { Provider = "Sqlite", ConnectionString = "Data Source=:memory:" };
        options.Retention.AlertDays = 0;
        Assert.Contains(options.Validate(), error => error.Contains("Database:Retention:AlertDays", StringComparison.Ordinal));
    }
}
