using AdoPulse.Api.Alerting;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Alerting;

/// <summary>F-061 criteria 1 and 2: the rules and the evaluator that opens and resolves alerts from collected data.</summary>
[Trait("Category", "Integration")]
public sealed class AlertEngineTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] _one = ["DefaultCollection"];

    private readonly TestClock _clock = new(_now);
    private readonly TestApi _api;
    private int _next;

    public AlertEngineTests() => _api = new(testServices: services => services.AddSingleton<TimeProvider>(_clock));

    public void Dispose() => _api.Dispose();

    private async Task<Guid> ProfileAsync(string[]? collections = null)
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, new
        {
            name = "Prod ADO",
            kind = "Server",
            baseUrl = "https://ado.example.local/tfs",
            collections = collections ?? _one,
            apiVersion = "7.0",
            authMode = "Pat",
            secret = "example-pat-for-tests-only",
        });
        return profile.Id;
    }

    private async Task StoreAsync(params object[] rows)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        foreach (var row in rows)
        {
            db.Add(row);
        }
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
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

    private async Task<List<Alert>> AlertsAsync(string? condition = null)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().Alerts.AsNoTracking()
            .Where(alert => condition == null || alert.Condition == condition)
            .OrderBy(alert => alert.Id).ToListAsync(TestContext.Current.CancellationToken);
    }

    private Task SetRuleAsync(Guid profile, string condition, Action<AlertRule> change) =>
        ChangeAsync(async db => change(await db.AlertRules.SingleAsync(rule => rule.ProfileId == profile && rule.Condition == condition, TestContext.Current.CancellationToken)));

    private AgentSnapshot Agent(Guid profile, int pool, string poolName, string status, bool busy, DateTimeOffset? at = null) => new()
    {
        ProfileId = profile,
        PoolId = pool,
        PoolName = poolName,
        AgentId = ++_next,
        AgentName = $"agent-{_next}",
        Status = status,
        Enabled = true,
        Busy = busy,
        Version = "3.230.0",
        CapturedAt = at ?? _clock.GetUtcNow().AddMinutes(-1),
    };

    private QueueSnapshot Queue(Guid profile, int pool, string poolName) => new()
    {
        ProfileId = profile,
        PoolId = pool,
        PoolName = poolName,
        CapturedAt = _clock.GetUtcNow().AddMinutes(-1),
    };

    private CompletedBuild Run(Guid profile, double minutesAgo, string result) => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        ProjectName = "Platform",
        BuildId = ++_next,
        DefinitionId = 7,
        DefinitionName = "CI",
        BuildNumber = $"2026.{_next}",
        FinishTime = _clock.GetUtcNow().AddMinutes(-minutesAgo),
        Result = result,
    };

    private BuildsCapture Capture(Guid profile) => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        CapturedAt = _clock.GetUtcNow().AddMinutes(-1),
    };

    private JobWait Wait(Guid profile, double seconds) => new()
    {
        ProfileId = profile,
        PoolId = 1,
        RequestId = ++_next,
        QueuedAt = _clock.GetUtcNow().AddMinutes(-10).AddSeconds(-seconds),
        AssignedAt = _clock.GetUtcNow().AddMinutes(-10),
        WaitSeconds = seconds,
    };

    private CollectorRun JobRun(Guid profile, string job, string outcome, string collection = "DefaultCollection") => new()
    {
        ProfileId = profile,
        Collection = collection,
        Job = job,
        StartedAt = _clock.GetUtcNow().AddSeconds(-20),
        FinishedAt = _clock.GetUtcNow().AddSeconds(-10),
        Outcome = outcome,
    };

    private EnvironmentDeployment Deployment(Guid profile, int environment, string name, double minutesAgo, string result) => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        Project = "Payments",
        EnvironmentId = environment,
        Environment = name,
        RecordId = ++_next,
        Pipeline = "Deploy",
        Result = result,
        FinishTime = _clock.GetUtcNow().AddMinutes(-minutesAgo),
    };

    [Fact]
    public async Task The_first_run_creates_one_rule_per_condition_with_its_defaults()
    {
        var profile = await ProfileAsync();

        await RunAsync(profile);

        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var rules = await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().AlertRules.AsNoTracking()
            .Where(rule => rule.ProfileId == profile).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(AlertConditions.All.Order(), rules.Select(rule => rule.Condition).Order());
        Assert.All(rules, rule => Assert.Equal((true, true, false, false), (rule.Enabled, rule.InApp, rule.Email, rule.Webhook)));
        Assert.Equal([(AlertConditions.AgentsOffline, (double?)1), (AlertConditions.FailedRuns, 1), (AlertConditions.WaitP95, 5)],
            rules.Where(rule => rule.Threshold is not null).Select(rule => (rule.Condition, rule.Threshold)).Order());
    }

    [Fact]
    public async Task A_pool_without_an_idle_agent_opens_one_alert_that_resolves_when_an_agent_is_idle_and_a_recurrence_opens_a_new_one()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Agent(profile, 1, "Linux", "online", busy: false), Agent(profile, 2, "Windows", "online", busy: true),
            Queue(profile, 1, "Linux"), Queue(profile, 2, "Windows"), Queue(profile, 3, "Mac"));

        await RunAsync(profile);
        await RunAsync(profile);

        var open = await AlertsAsync(AlertConditions.IdleAgents);
        Assert.Equal([("Mac", "Mac: no agents"), ("Windows", "Windows: 0 of 1 agents idle")],
            open.Select(alert => (alert.Subject, alert.Summary)).Order());
        Assert.All(open, alert => Assert.Equal((_now, (DateTimeOffset?)null), (alert.OpenedAt, alert.ResolvedAt)));

        _clock.Advance(TimeSpan.FromMinutes(5));
        await StoreAsync(Agent(profile, 1, "Linux", "online", busy: false), Agent(profile, 2, "Windows", "online", busy: false),
            Queue(profile, 1, "Linux"), Queue(profile, 2, "Windows"), Queue(profile, 3, "Mac"));
        await RunAsync(profile);
        var windows = (await AlertsAsync(AlertConditions.IdleAgents)).Single(alert => alert.Subject == "Windows");
        Assert.Equal(_now.AddMinutes(5), windows.ResolvedAt);

        _clock.Advance(TimeSpan.FromMinutes(5));
        await StoreAsync(Agent(profile, 1, "Linux", "online", busy: false), Agent(profile, 2, "Windows", "online", busy: true),
            Queue(profile, 1, "Linux"), Queue(profile, 2, "Windows"), Queue(profile, 3, "Mac"));
        await RunAsync(profile);
        Assert.Equal(2, (await AlertsAsync(AlertConditions.IdleAgents)).Count(alert => alert.Subject == "Windows"));
        Assert.Single(await AlertsAsync(AlertConditions.IdleAgents), alert => alert.Subject == "Windows" && alert.ResolvedAt is null);
    }

    [Fact]
    public async Task Missing_data_neither_opens_nor_resolves_an_alert()
    {
        var profile = await ProfileAsync();
        await RunAsync(profile);
        Assert.Empty(await AlertsAsync());

        await StoreAsync(Agent(profile, 2, "Windows", "online", busy: true), Run(profile, 5, "failed"), Capture(profile));
        await RunAsync(profile);
        Assert.Equal(2, (await AlertsAsync()).Count(alert => alert.ResolvedAt is null));

        // Every collected row is gone (retention, or a new database): nothing to judge by, so the alerts stay open.
        await ChangeAsync(async db =>
        {
            await db.AgentSnapshots.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
            await db.CompletedBuilds.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
            await db.BuildsCaptures.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        });
        await RunAsync(profile);
        Assert.Equal(2, (await AlertsAsync()).Count(alert => alert.ResolvedAt is null));
    }

    [Fact]
    public async Task Thresholds_decide_the_wait_failed_runs_and_offline_agents_alerts()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Wait(profile, 600), Queue(profile, 1, "Linux"),
            Run(profile, 5, "failed"), Run(profile, 10, "partiallySucceeded"), Run(profile, 90, "failed"), Capture(profile),
            Agent(profile, 1, "Linux", "online", busy: false), Agent(profile, 1, "Linux", "offline", busy: false), Agent(profile, 1, "Linux", "offline", busy: false));

        await RunAsync(profile);

        Assert.Equal("p95 wait 10.0 min, over 5 min", Assert.Single(await AlertsAsync(AlertConditions.WaitP95)).Summary);
        Assert.Equal("2 failed runs in the last hour", Assert.Single(await AlertsAsync(AlertConditions.FailedRuns)).Summary);
        Assert.Equal(("Linux", "Linux: 2 of 3 agents offline"),
            (Assert.Single(await AlertsAsync(AlertConditions.AgentsOffline)).Subject, (await AlertsAsync(AlertConditions.AgentsOffline))[0].Summary));

        // Exactly at the threshold still alerts.
        await SetRuleAsync(profile, AlertConditions.AgentsOffline, rule => rule.Threshold = 2);
        await RunAsync(profile);
        Assert.Null(Assert.Single(await AlertsAsync(AlertConditions.AgentsOffline)).ResolvedAt);

        await SetRuleAsync(profile, AlertConditions.WaitP95, rule => rule.Threshold = 15);
        await SetRuleAsync(profile, AlertConditions.FailedRuns, rule => rule.Threshold = 3);
        await SetRuleAsync(profile, AlertConditions.AgentsOffline, rule => rule.Threshold = 3);
        await RunAsync(profile);

        Assert.All(await AlertsAsync(), alert => Assert.NotNull(alert.ResolvedAt));
    }

    [Fact]
    public async Task A_late_or_failing_collector_job_opens_an_alert_per_job_and_one_not_run_yet_does_not()
    {
        var profile = await ProfileAsync();
        // Agents and queue are server-wide jobs (F-081): their runs are recorded once for all collections.
        await StoreAsync(JobRun(profile, "agents", CollectorRun.Failed, CollectorRun.AllCollections),
            JobRun(profile, "queue", CollectorRun.Succeeded, CollectorRun.AllCollections));

        await RunAsync(profile);
        var alert = Assert.Single(await AlertsAsync(AlertConditions.Collector));
        Assert.Equal(("agents", "agents is failing"), (alert.Subject, alert.Summary));

        _clock.Advance(TimeSpan.FromSeconds(30));
        await StoreAsync(JobRun(profile, "agents", CollectorRun.Succeeded, CollectorRun.AllCollections));
        await RunAsync(profile);
        Assert.NotNull(Assert.Single(await AlertsAsync(AlertConditions.Collector)).ResolvedAt);
    }

    [Fact]
    public async Task With_two_collections_the_pool_rules_raise_one_alert_per_pool_keyed_by_its_id()
    {
        var profile = await ProfileAsync(["DefaultCollection", "Archive"]);
        // Linux: every agent busy or offline (no idle agent, 2 offline); Windows: one idle; Mac: queued only, no agents.
        await StoreAsync(
            Agent(profile, 1, "Linux", "online", busy: true), Agent(profile, 1, "Linux", "offline", busy: false), Agent(profile, 1, "Linux", "offline", busy: false),
            Agent(profile, 2, "Windows", "online", busy: false),
            Queue(profile, 1, "Linux"), Queue(profile, 2, "Windows"), Queue(profile, 3, "Mac"));

        await RunAsync(profile);

        Assert.Equal([("1", "Linux", "Linux: 0 of 3 agents idle"), ("3", "Mac", "Mac: no agents")],
            (await AlertsAsync(AlertConditions.IdleAgents)).Select(alert => (alert.SubjectKey, alert.Subject, alert.Summary)).Order());
        Assert.Equal([("1", "Linux", "Linux: 2 of 3 agents offline")],
            (await AlertsAsync(AlertConditions.AgentsOffline)).Select(alert => (alert.SubjectKey, alert.Subject, alert.Summary)));
    }

    [Fact]
    public async Task With_two_collections_a_failing_server_wide_job_opens_one_collector_alert()
    {
        var profile = await ProfileAsync(["DefaultCollection", "Archive"]);
        await StoreAsync(JobRun(profile, "agents", CollectorRun.Failed, CollectorRun.AllCollections),
            JobRun(profile, "builds", CollectorRun.Succeeded), JobRun(profile, "builds", CollectorRun.Succeeded, "Archive"));

        await RunAsync(profile);

        var alert = Assert.Single(await AlertsAsync(AlertConditions.Collector));
        Assert.Equal(("agents", "agents is failing"), (alert.Subject, alert.Summary));
    }

    [Fact]
    public async Task A_collector_job_that_has_not_run_yet_leaves_its_alert_as_it_is()
    {
        var profile = await ProfileAsync();
        await StoreAsync(new Alert
        {
            ProfileId = profile,
            Condition = AlertConditions.Collector,
            SubjectKey = "workItems",
            Subject = "workItems",
            Summary = "workItems is late",
            OpenedAt = _now.AddHours(-1),
        });

        // No run is recorded for any job: no data, so nothing resolves.
        await RunAsync(profile);

        Assert.Null(Assert.Single(await AlertsAsync(AlertConditions.Collector)).ResolvedAt);
    }

    [Fact]
    public async Task A_degraded_platform_opens_an_alert_too()
    {
        var profile = await ProfileAsync();
        PlatformCheck Check(string outcome, int secondsAgo) => new()
        {
            ProfileId = profile,
            Collection = "DefaultCollection",
            CheckedAt = _clock.GetUtcNow().AddSeconds(-secondsAgo),
            Outcome = outcome,
            DurationMilliseconds = 100,
        };
        // One failure in three recent checks: not down, but under 99% available.
        await StoreAsync(Check("success", 90), Check("networkError", 60), Check("success", 30));

        await RunAsync(profile);

        Assert.StartsWith("Azure DevOps is degraded", Assert.Single(await AlertsAsync(AlertConditions.Platform)).Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_down_platform_opens_an_alert_that_resolves_when_it_answers_again()
    {
        var profile = await ProfileAsync();
        PlatformCheck Check(string outcome) => new()
        {
            ProfileId = profile,
            Collection = "DefaultCollection",
            CheckedAt = _clock.GetUtcNow().AddSeconds(-30),
            Outcome = outcome,
            DurationMilliseconds = 100,
        };
        await StoreAsync(Check("networkError"), Check("networkError"), Check("networkError"));

        await RunAsync(profile);
        var alert = Assert.Single(await AlertsAsync(AlertConditions.Platform));
        Assert.StartsWith("Azure DevOps is down", alert.Summary, StringComparison.Ordinal);

        _clock.Advance(TimeSpan.FromHours(2));
        await StoreAsync(Check("success"));
        await RunAsync(profile);
        Assert.NotNull(Assert.Single(await AlertsAsync(AlertConditions.Platform)).ResolvedAt);
    }

    [Fact]
    public async Task A_failed_deployment_to_a_production_tier_environment_opens_an_alert_until_a_later_one_succeeds()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Deployment(profile, 1, "Prod", 30, "succeeded"), Deployment(profile, 1, "Prod", 10, "failed"),
            Deployment(profile, 2, "Dev", 5, "failed"),
            Deployment(profile, 3, "Edge", 5, "abandoned"),
            new EnvironmentTierOverride { ProfileId = profile, NameKey = "EDGE", Name = "Edge", Tier = "Production" });

        await RunAsync(profile);
        Assert.Equal([("Payments · Edge", "Deployment to Edge (Payments) abandoned"), ("Payments · Prod", "Deployment to Prod (Payments) failed")],
            (await AlertsAsync(AlertConditions.ProductionDeploymentFailed)).Select(alert => (alert.Subject, alert.Summary)).Order());

        _clock.Advance(TimeSpan.FromMinutes(5));
        await StoreAsync(Deployment(profile, 1, "Prod", 1, "succeeded"));
        await RunAsync(profile);
        Assert.Equal([("Payments · Edge", true), ("Payments · Prod", false)],
            (await AlertsAsync(AlertConditions.ProductionDeploymentFailed)).Select(alert => (alert.Subject, alert.ResolvedAt is null)).Order());
    }

    [Fact]
    public async Task A_disabled_rule_opens_nothing_and_resolves_its_open_alerts()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Run(profile, 5, "failed"), Capture(profile));
        await RunAsync(profile);
        Assert.Null(Assert.Single(await AlertsAsync(AlertConditions.FailedRuns)).ResolvedAt);

        await SetRuleAsync(profile, AlertConditions.FailedRuns, rule => rule.Enabled = false);
        await RunAsync(profile);

        Assert.NotNull(Assert.Single(await AlertsAsync(AlertConditions.FailedRuns)).ResolvedAt);
    }
}
