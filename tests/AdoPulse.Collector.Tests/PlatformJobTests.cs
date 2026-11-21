using System.Net;
using AdoPulse.AzureDevOps;
using AdoPulse.AzureDevOps.Http;
using AdoPulse.Collector.Jobs;
using AdoPulse.Collector.Platform;
using AdoPulse.Collector.Tests.Support;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Collector.Tests;

/// <summary>F-051 criteria 1 and 2: request totals per minute, and the platform job's checks and pending projects.</summary>
public sealed class PlatformJobTests
{
    private static Task<CollectorHarness> StartAsync(Dictionary<string, string?>? settings = null) =>
        CollectorHarness.StartAsync(settings ?? [], services =>
        {
            CollectorHarness.OnlyJobs()(services);
            services.AddSingleton<ICollectorJob, PlatformJob>();
        });

    private static readonly ProbeArea _tested = new() { Area = "core", Status = "available" };

    private static async Task<List<T>> ReadAsync<T>(CollectorHarness harness, Func<AdoPulseDbContext, IQueryable<T>> query)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>()).ToListAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Projects - List: one project for the check, and the pending ones by stateFilter (or a failure for those only).</summary>
    private static FakeAdo Server(Dictionary<string, string>? pending = null, HttpStatusCode status = HttpStatusCode.OK, List<string>? queries = null,
        HttpStatusCode stateStatus = HttpStatusCode.OK) =>
        new((request, _) =>
        {
            var query = request.RequestUri!.Query;
            lock (queries ?? [])
            {
                queries?.Add(Uri.UnescapeDataString(query));
            }
            if (status != HttpStatusCode.OK)
            {
                return Task.FromResult(FakeAdo.Json("{\"message\":\"down\"}", status));
            }
            var state = System.Web.HttpUtility.ParseQueryString(query)["stateFilter"];
            if (state is not null && stateStatus != HttpStatusCode.OK)
            {
                return Task.FromResult(FakeAdo.Json("{\"message\":\"down\"}", stateStatus));
            }
            var projects = state is null
                ? ["{\"id\":\"00000000-0000-0000-0000-000000000001\",\"name\":\"Platform\",\"state\":\"wellFormed\"}"]
                : (pending ?? []).Where(entry => entry.Value == state).Select(entry =>
                    $"{{\"id\":\"{Guid.NewGuid()}\",\"name\":\"{entry.Key}\",\"state\":\"{state}\",\"lastUpdateTime\":\"2026-11-16T06:00:00Z\"}}").ToArray();
            return Task.FromResult(FakeAdo.Json($"{{\"count\":{projects.Length},\"value\":[{string.Join(',', projects)}]}}"));
        });

    [Fact]
    public void Observations_add_up_per_minute_and_area_with_latency_buckets_and_only_finished_minutes_are_taken()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 11, 16, 9, 0, 30, TimeSpan.Zero));
        var metrics = new PlatformMetrics(clock);
        var profile = Guid.NewGuid();
        var observer = metrics.For(profile);

        observer.Observe(new RequestObservation("build", RequestOutcome.Success, TimeSpan.FromMilliseconds(40)));
        observer.Observe(new RequestObservation("build", RequestOutcome.Success, TimeSpan.FromMilliseconds(50)));
        observer.Observe(new RequestObservation("build", RequestOutcome.Success, TimeSpan.FromMilliseconds(700)));
        observer.Observe(new RequestObservation("build", RequestOutcome.ServerError, TimeSpan.FromMilliseconds(12_000)));
        observer.Observe(new RequestObservation("build", RequestOutcome.CircuitOpen, TimeSpan.Zero));
        observer.Observe(new RequestObservation("wit", RequestOutcome.Throttled, TimeSpan.FromMilliseconds(100)));
        metrics.For(Guid.NewGuid()).Observe(new RequestObservation("build", RequestOutcome.Success, TimeSpan.FromMilliseconds(1)));

        Assert.Empty(metrics.TakeFinished(profile));
        clock.Advance(TimeSpan.FromSeconds(31));
        observer.Observe(new RequestObservation("build", RequestOutcome.Timeout, TimeSpan.FromSeconds(30)));
        var taken = metrics.TakeFinished(profile).OrderBy(minute => minute.Area).ToList();

        Assert.Equal(["build", "wit"], taken.Select(minute => minute.Area));
        var build = taken[0];
        Assert.Equal(new DateTimeOffset(2026, 11, 16, 9, 0, 0, TimeSpan.Zero), build.Minute);
        Assert.Equal((3, 1, 1, 0), (build.Successes, build.ServerErrors, build.CircuitOpen, build.Timeouts));
        Assert.Equal((12_790L, 12_000L), (build.TotalMilliseconds, build.MaxMilliseconds));
        // 40 and exactly 50 ms in the first bucket (bounds are inclusive), 700 ms in the 1 s bucket, 12 s past the last
        // bound; the refused request has no time.
        Assert.Equal([2, 0, 0, 0, 1, 0, 0, 0, 1], build.Latency);
        Assert.Equal(1, taken[1].Throttled);
        Assert.Empty(metrics.TakeFinished(profile));
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, Assert.Single(metrics.TakeFinished(profile)).Timeouts);
    }

    [Fact]
    public async Task Each_run_checks_the_collection_once_and_records_how_it_went()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Checked", null, _tested);
        var queries = new List<string>();
        harness.Clients.Serve("Checked", () => new TimedFake(Server(queries: queries), harness.Clock, TimeSpan.FromMilliseconds(180)));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        var check = Assert.Single(await ReadAsync(harness, db => db.PlatformChecks));
        Assert.Equal(("DefaultCollection", "success", harness.Clock.GetUtcNow()), (check.Collection, check.Outcome, check.CheckedAt));
        // The clock adds 180 ms to the one request the check sends; real time adds a little.
        Assert.InRange(check.DurationMilliseconds, 180, 2000);
        Assert.Contains(queries, query => query.Contains("$top=1", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "serverError")]
    [InlineData(HttpStatusCode.Unauthorized, "clientError")]
    public async Task A_failed_check_is_recorded_and_the_run_still_succeeds(HttpStatusCode status, string outcome)
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Down", null, _tested);
        harness.Clients.Serve("Down", () => Server(status: status));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.Equal(outcome, Assert.Single(await ReadAsync(harness, db => db.PlatformChecks)).Outcome);
    }

    [Fact]
    public async Task A_check_the_open_circuit_refuses_is_recorded_as_such()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Paused", null, _tested);
        var breaker = new CircuitBreaker(harness.Clock, threshold: 1);
        breaker.RecordFailure();
        harness.Clients.Serve("Paused", connection => AdoClient.Create(connection, breaker: breaker, transport: Server()));

        await harness.TickAsync();

        Assert.Equal("circuitOpen", Assert.Single(await ReadAsync(harness, db => db.PlatformChecks)).Outcome);
    }

    [Fact]
    public async Task Projects_being_created_or_deleted_are_listed_and_replaced_each_run()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Pending", null, _tested);
        var pending = new Dictionary<string, string> { ["Migration Sandbox"] = "createPending", ["Old Tools"] = "deleting", ["Fresh"] = "new" };
        harness.Clients.Serve("Pending", () => Server(pending));

        await harness.TickAsync();
        var first = await ReadAsync(harness, db => db.PendingProjects.OrderBy(project => project.Name));
        pending.Remove("Old Tools");
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await harness.TickAsync();
        var second = await ReadAsync(harness, db => db.PendingProjects.OrderBy(project => project.Name));

        Assert.Equal([("Fresh", "new"), ("Migration Sandbox", "createPending"), ("Old Tools", "deleting")], first.Select(project => (project.Name, project.State)));
        Assert.Equal(new DateTimeOffset(2026, 11, 16, 6, 0, 0, TimeSpan.Zero), first[1].LastUpdateTime);
        Assert.Equal(["Fresh", "Migration Sandbox"], second.Select(project => project.Name));
        Assert.All(second, project => Assert.Equal(harness.Clock.GetUtcNow(), project.SeenAt));
    }

    [Fact]
    public async Task Pending_projects_are_kept_when_the_server_cannot_be_read()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Flaky", null, _tested);
        harness.Clients.Serve("Flaky", () => Server(new Dictionary<string, string> { ["Migration Sandbox"] = "createPending" }));
        await harness.TickAsync();
        // The check answers, but listing projects by state fails: the last list stays.
        harness.Clients.Serve("Flaky", () => Server(stateStatus: HttpStatusCode.Forbidden));
        harness.Clock.Advance(TimeSpan.FromMinutes(1));

        await harness.TickAsync();

        Assert.Equal("Migration Sandbox", Assert.Single(await ReadAsync(harness, db => db.PendingProjects)).Name);
        Assert.All(await ReadAsync(harness, db => db.PlatformChecks), check => Assert.Equal("success", check.Outcome));
    }

    [Fact]
    public async Task Finished_minutes_are_saved_and_a_minute_seen_again_is_merged_into_its_row()
    {
        await using var harness = await StartAsync();
        var profile = await harness.AddProfileAsync("Totals", ["DefaultCollection", "Second"], _tested);
        harness.Clients.Serve("Totals", () => Server());
        var metrics = harness.Services.GetRequiredService<PlatformMetrics>();
        var now = harness.Clock.GetUtcNow();
        var minute = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, TimeSpan.Zero);
        metrics.For(profile.Id).Observe(new RequestObservation("build", RequestOutcome.Success, TimeSpan.FromMilliseconds(300)));
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await harness.TickAsync();
        var saved = Assert.Single(await ReadAsync(harness, db => db.PlatformMinutes));
        Assert.Equal((minute, 1, 0, 300L), (saved.Minute, saved.Successes, saved.ServerErrors, saved.MaxMilliseconds));

        // The clock steps back (a time correction): the same minute is seen again, and merged into its stored row.
        harness.Clock.Advance(TimeSpan.FromMinutes(-1));
        metrics.For(profile.Id).Observe(new RequestObservation("build", RequestOutcome.ServerError, TimeSpan.FromMilliseconds(900)));
        harness.Clock.Advance(TimeSpan.FromMinutes(2));
        await harness.TickAsync();

        var merged = Assert.Single(await ReadAsync(harness, db => db.PlatformMinutes));
        Assert.Equal((minute, 1, 1, 900L, 1200L), (merged.Minute, merged.Successes, merged.ServerErrors, merged.MaxMilliseconds, merged.TotalMilliseconds));
        Assert.Equal(2, merged.Latency.Sum());
        // Two collections, a check each per run.
        Assert.Equal(4, (await ReadAsync(harness, db => db.PlatformChecks)).Count);
    }

    [Fact]
    public async Task A_connection_never_tested_is_skipped()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Untested");

        await harness.TickAsync();

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal(CollectorRun.Skipped, run.Outcome);
        Assert.Contains("Test connection", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Is_registered_every_60_seconds_by_default_with_its_own_settings()
    {
        await using var harness = await CollectorHarness.StartAsync(new Dictionary<string, string?> { ["Collector:Jobs:Platform:IntervalSeconds"] = "120" });

        var job = harness.Services.GetServices<ICollectorJob>().Single(candidate => candidate.Name == "platform");

        Assert.Equal((true, 60), (new CollectorOptions().Jobs.Platform.Enabled, new CollectorOptions().Jobs.Platform.IntervalSeconds));
        Assert.Equal(120, job.Settings.IntervalSeconds);
        var options = new CollectorOptions();
        options.Jobs.Platform.IntervalSeconds = 5;
        Assert.Contains("Collector:Jobs:Platform:IntervalSeconds", new CollectorOptionsValidator().Validate(null, options).FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>Moves the clock on by a fixed time for each request, so durations are known.</summary>
    private sealed class TimedFake(HttpMessageHandler inner, TestClock clock, TimeSpan each) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            clock.Elapse(each);
            return base.SendAsync(request, cancellationToken);
        }
    }
}
