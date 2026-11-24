using AdoPulse.Api.Alerting;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Alerting;

/// <summary>F-061 criteria 4 to 6: opening and resolving notify the rule's channels that are set up, within the hourly cap.</summary>
[Trait("Category", "Integration")]
public sealed class AlertNotificationTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] _one = ["DefaultCollection"];

    private readonly TestClock _clock = new(_now);
    private readonly FakeChannel _channel = new();
    private readonly TestApi _api;
    private int _next;

    public AlertNotificationTests() => _api = new(
        settings: new Dictionary<string, string?> { ["Alerting:MaxPerChannelPerHour"] = "2" },
        testServices: services =>
        {
            services.AddSingleton<TimeProvider>(_clock);
            services.AddSingleton<IAlertChannel>(_channel);
        });

    public void Dispose() => _api.Dispose();

    /// <summary>A channel that records what it was asked to send; on for rules with the webhook flag.</summary>
    private sealed class FakeChannel : IAlertChannel
    {
        public List<AlertMessage> Sent { get; } = [];

        public bool Fail { get; set; }

        public string Name => "fake";

        public bool IsConfigured(AlertSettings settings) => true;

        public bool IsOn(AlertRule rule) => rule.Webhook;

        public Task SendAsync(AlertMessage message, AlertSettings settings, CancellationToken cancellationToken)
        {
            if (Fail)
            {
                throw new AlertDeliveryException("The fake host could not be reached.");
            }
            Sent.Add(message);
            return Task.CompletedTask;
        }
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

    private async Task ChangeAsync(Func<AdoPulseDbContext, Task> change)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        await change(db);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private async Task RunAsync(Guid profile)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        var connection = await db.ConnectionProfiles.SingleAsync(candidate => candidate.Id == profile, TestContext.Current.CancellationToken);
        await scope.ServiceProvider.GetRequiredService<AlertEngine>().RunAsync(connection, TestContext.Current.CancellationToken);
    }

    private async Task<List<AlertNotification>> NotificationsAsync()
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().AlertNotifications.AsNoTracking()
            .OrderBy(notification => notification.Id).ToListAsync(TestContext.Current.CancellationToken);
    }

    private Task Pools(Guid profile, params (int Id, string Name, bool Busy)[] pools) => ChangeAsync(db =>
    {
        foreach (var pool in pools)
        {
            db.AgentSnapshots.Add(new AgentSnapshot
            {
                ProfileId = profile,
                Collection = "DefaultCollection",
                PoolId = pool.Id,
                PoolName = pool.Name,
                AgentId = ++_next,
                AgentName = $"agent-{_next}",
                Status = "online",
                Enabled = true,
                Busy = pool.Busy,
                Version = "3.230.0",
                CapturedAt = _clock.GetUtcNow(),
            });
        }
        return Task.CompletedTask;
    });

    private Task WebhookOn(Guid profile, string condition) => ChangeAsync(async db =>
        (await db.AlertRules.SingleAsync(rule => rule.ProfileId == profile && rule.Condition == condition, TestContext.Current.CancellationToken)).Webhook = true);

    [Fact]
    public async Task Opening_and_resolving_notify_the_channels_the_rule_uses_and_record_each()
    {
        var profile = await ProfileAsync();
        await RunAsync(profile);
        await WebhookOn(profile, AlertConditions.IdleAgents);
        await Pools(profile, (1, "Linux", true));

        await RunAsync(profile);
        _clock.Advance(TimeSpan.FromMinutes(1));
        await Pools(profile, (1, "Linux", false));
        await RunAsync(profile);

        Assert.Equal([(AlertEngine.Opened, "Linux"), (AlertEngine.Resolved, "Linux")], _channel.Sent.Select(message => (message.Event, message.Alert.Subject)));
        Assert.Equal("Prod ADO", _channel.Sent[0].Connection);
        Assert.Equal([("fake", AlertEngine.Opened, "sent"), ("fake", AlertEngine.Resolved, "sent")],
            (await NotificationsAsync()).Select(notification => (notification.Channel, notification.Event, notification.Outcome)));
    }

    [Fact]
    public async Task A_rule_without_the_channel_and_a_channel_not_set_up_send_nothing()
    {
        var profile = await ProfileAsync();
        await Pools(profile, (1, "Linux", true));

        // No rule uses the fake channel; email and webhook are not set up (no settings at all).
        await RunAsync(profile);

        Assert.Empty(_channel.Sent);
        Assert.Empty(await NotificationsAsync());
    }

    [Fact]
    public async Task Past_the_hourly_cap_notifications_are_dropped_and_counted_and_the_cap_frees_up_after_an_hour()
    {
        var profile = await ProfileAsync();
        await RunAsync(profile);
        await WebhookOn(profile, AlertConditions.IdleAgents);
        await Pools(profile, (1, "Linux", true), (2, "Windows", true), (3, "Mac", true));

        await RunAsync(profile);

        Assert.Equal(2, _channel.Sent.Count);
        var notifications = await NotificationsAsync();
        Assert.Equal(["sent", "sent", "dropped"], notifications.Select(notification => notification.Outcome));
        Assert.Contains("More than 2 notifications", notifications[2].Error, StringComparison.Ordinal);

        _clock.Advance(TimeSpan.FromMinutes(61));
        await Pools(profile, (1, "Linux", false), (2, "Windows", true), (3, "Mac", true));
        await RunAsync(profile);
        Assert.Equal(3, _channel.Sent.Count);
    }

    [Fact]
    public async Task Dropped_notifications_do_not_use_up_the_hourly_cap()
    {
        var profile = await ProfileAsync();
        await RunAsync(profile);
        await WebhookOn(profile, AlertConditions.IdleAgents);
        await Pools(profile, (1, "Linux", true), (2, "Windows", true));
        await RunAsync(profile);
        _clock.Advance(TimeSpan.FromMinutes(30));
        await Pools(profile, (1, "Linux", true), (2, "Windows", true), (3, "Mac", true), (4, "Solaris", true));
        await RunAsync(profile);
        Assert.Equal(2, (await NotificationsAsync()).Count(notification => notification.Outcome == "dropped"));

        // An hour after the two sent ones, only the two dropped ones are recent: they do not count, so this one is sent.
        _clock.Advance(TimeSpan.FromMinutes(31));
        await Pools(profile, (1, "Linux", true), (2, "Windows", true), (3, "Mac", true), (4, "Solaris", true), (5, "Bsd", true));
        await RunAsync(profile);

        Assert.Equal("sent", (await NotificationsAsync())[^1].Outcome);
        Assert.Equal("Bsd", _channel.Sent[^1].Alert.Subject);
    }

    [Fact]
    public async Task A_failed_delivery_is_recorded_with_its_reason_and_the_alert_stays_open()
    {
        var profile = await ProfileAsync();
        await RunAsync(profile);
        await WebhookOn(profile, AlertConditions.IdleAgents);
        await Pools(profile, (1, "Linux", true));
        _channel.Fail = true;

        await RunAsync(profile);

        var notification = Assert.Single(await NotificationsAsync());
        Assert.Equal(("failed", "The fake host could not be reached."), (notification.Outcome, notification.Error));
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        Assert.Null((await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().Alerts.SingleAsync(TestContext.Current.CancellationToken)).ResolvedAt);
    }
}
