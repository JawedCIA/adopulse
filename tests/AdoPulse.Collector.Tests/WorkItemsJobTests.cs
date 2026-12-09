using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using AdoPulse.AzureDevOps;
using AdoPulse.Collector.Jobs;
using AdoPulse.Collector.Tests.Support;
using AdoPulse.Data;
using AdoPulse.MockAdo;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AdoPulse.Collector.Tests;

/// <summary>F-040 criteria 1 and 2: the work items job.</summary>
public sealed partial class WorkItemsJobTests
{
    private const string Pat = "example-pat-for-work-item-tests";

    /// <summary>
    /// A scripted server with one project "Platform" (and optionally more): WIQL by id position and changed
    /// date, as the job writes it; reads by id that leave out deleted items; types and their states.
    /// </summary>
    private sealed partial class Server
    {
        public Dictionary<int, (string Project, string Type, string State, DateTimeOffset Changed)> Items { get; } = [];

        public List<string> Projects { get; } = ["Platform"];

        public Dictionary<string, (string State, string Category)[]> Types { get; } = new()
        {
            ["Product Backlog Item"] = [("New", "Proposed"), ("Committed", "InProgress"), ("Done", "Completed")],
            ["Change Request"] = [("New", "Proposed"), ("Ready for QA", "InProgress"), ("Done", "Completed"), ("Parked", "OnHold")],
        };

        public List<(string Query, bool TimePrecision, int Top)> Queries { get; } = [];

        /// <summary>Analytics OData queries received (F-044), and the status to answer them with (null: the counts).</summary>
        public List<string> ODataQueries { get; } = [];

        public HttpStatusCode? ODataStatus { get; set; }

        [GeneratedRegex(@"\[System\.Id\] > (\d+)")]
        private static partial Regex IdAfter();

        [GeneratedRegex(@"\[System\.ChangedDate\] >= '([^']+)'")]
        private static partial Regex ChangedAfter();

        public FakeAdo Handler() => new((request, _) =>
        {
            var uri = request.RequestUri!;
            var path = Uri.UnescapeDataString(uri.AbsolutePath);
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            if (path.EndsWith("/_apis/projects", StringComparison.Ordinal))
            {
                var projects = Projects.Select(name => $"{{\"id\":\"{Guid.NewGuid()}\",\"name\":\"{name}\"}}");
                return Task.FromResult(FakeAdo.Json($"{{\"count\":{Projects.Count},\"value\":[{string.Join(',', projects)}]}}"));
            }
            if (path.EndsWith("/states", StringComparison.Ordinal))
            {
                var type = path.Split('/')[^2];
                var states = Types[type].Select(state => $"{{\"name\":\"{state.State}\",\"color\":\"b2b2b2\",\"category\":\"{state.Category}\"}}");
                return Task.FromResult(FakeAdo.Json($"{{\"count\":{Types[type].Length},\"value\":[{string.Join(',', states)}]}}"));
            }
            if (path.EndsWith("/_apis/wit/workitemtypes", StringComparison.Ordinal))
            {
                var types = Types.Keys.Select(name => $"{{\"name\":\"{name}\",\"referenceName\":\"Custom.{name.Replace(" ", "", StringComparison.Ordinal)}\",\"isDisabled\":false}}");
                return Task.FromResult(FakeAdo.Json($"{{\"count\":{Types.Count},\"value\":[{string.Join(',', types)}]}}"));
            }
            if (path.EndsWith("/_apis/wit/wiql", StringComparison.Ordinal))
            {
                var project = path.Split('/')[^4];
                var text = JsonDocument.Parse(request.Content!.ReadAsStringAsync(CancellationToken.None).Result).RootElement.GetProperty("query").GetString()!;
                var top = int.Parse(query["$top"]!, CultureInfo.InvariantCulture);
                Queries.Add((text, query["timePrecision"] == "true", top));
                var after = int.Parse(IdAfter().Match(text).Groups[1].Value, CultureInfo.InvariantCulture);
                var changed = ChangedAfter().Match(text) is { Success: true } match
                    ? DateTimeOffset.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)
                    : (DateTimeOffset?)null;
                var ids = Items
                    .Where(item => item.Value.Project == project && item.Key > after && (changed is null || item.Value.Changed >= changed))
                    .Select(item => item.Key).Order().Take(top);
                return Task.FromResult(FakeAdo.Json($"{{\"workItems\":[{string.Join(',', ids.Select(id => $"{{\"id\":{id}}}"))}]}}"));
            }
            if (path.EndsWith("/_apis/wit/workitems", StringComparison.Ordinal))
            {
                Assert.Equal("omit", query["errorPolicy"]);
                var ids = query["ids"]!.Split(',').Select(id => int.Parse(id, CultureInfo.InvariantCulture)).ToList();
                Assert.InRange(ids.Count, 1, 200);
                var found = ids.Where(Items.ContainsKey).Select(id =>
                {
                    var item = Items[id];
                    return $"{{\"id\":{id},\"fields\":{{\"System.Id\":{id},\"System.TeamProject\":\"{item.Project}\",\"System.WorkItemType\":\"{item.Type}\"," +
                        $"\"System.State\":\"{item.State}\",\"System.ChangedDate\":\"{item.Changed:O}\"}}}}";
                });
                return Task.FromResult(FakeAdo.Json($"{{\"count\":{ids.Count},\"value\":[{string.Join(',', found)}]}}"));
            }
            if (path.Contains("/_odata/v2.0/WorkItems", StringComparison.Ordinal))
            {
                var project = path.Split('/')[^4];
                ODataQueries.Add($"{project}|{query["$apply"]}");
                if (ODataStatus is { } status)
                {
                    return Task.FromResult(FakeAdo.Json("{\"error\":{\"code\":\"0\",\"message\":\"VS403670: The query is not valid.\"}}", status));
                }
                var rows = Items.Values.Where(item => item.Project == project)
                    .GroupBy(item => (item.Type, item.State))
                    .Select(group => $"{{\"WorkItemType\":\"{group.Key.Type}\",\"State\":\"{group.Key.State}\",\"Count\":{group.Count()}}}");
                return Task.FromResult(FakeAdo.Json($"{{\"@odata.context\":\"x\",\"value\":[{string.Join(',', rows)}]}}"));
            }
            return Task.FromResult(FakeAdo.Json("{\"message\":\"no route\"}", HttpStatusCode.NotFound));
        });

        public void Add(int from, int to, DateTimeOffset changed, string project = "Platform", string type = "Product Backlog Item", string state = "New")
        {
            for (var id = from; id <= to; id++)
            {
                Items[id] = (project, type, state, changed);
            }
        }
    }

    private static Task<CollectorHarness> StartAsync(int maxPerRun = 20_000, string source = "Auto") =>
        CollectorHarness.StartAsync(
            new Dictionary<string, string?>
            {
                ["Collector:Jobs:WorkItems:MaxItemsPerProjectPerRun"] = maxPerRun.ToString(CultureInfo.InvariantCulture),
                ["Collector:Jobs:WorkItems:Source"] = source,
            },
            services =>
            {
                CollectorHarness.OnlyJobs()(services);
                services.AddSingleton<ICollectorJob, WorkItemsJob>();
            });

    private static async Task<T> ReadAsync<T>(CollectorHarness harness, Func<AdoPulseDbContext, Task<T>> read)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>());
    }

    private static Task<List<WorkItemRecord>> RecordsAsync(CollectorHarness harness) =>
        ReadAsync(harness, db => db.WorkItemRecords.AsNoTracking().OrderBy(r => r.ItemId).ToListAsync(TestContext.Current.CancellationToken));

    private static Task<WorkItemScan> ScanAsync(CollectorHarness harness, string project = "Platform") =>
        ReadAsync(harness, db => db.WorkItemScans.AsNoTracking().SingleAsync(s => s.Project == project, TestContext.Current.CancellationToken));

    private static Task<List<WorkItemCount>> CountsAsync(CollectorHarness harness) =>
        ReadAsync(harness, db => db.WorkItemCounts.AsNoTracking().OrderBy(c => c.Project).ThenBy(c => c.Type).ThenBy(c => c.State).ToListAsync(TestContext.Current.CancellationToken));

    [Fact]
    public async Task A_first_pass_bigger_than_one_run_resumes_where_it_stopped_until_complete()
    {
        await using var harness = await StartAsync(maxPerRun: 250);
        await harness.AddProfileAsync("Big");
        var server = new Server();
        server.Add(1, 600, harness.Clock.GetUtcNow().AddDays(-3));
        harness.Clients.Serve("Big", server.Handler);

        await harness.TickAsync();
        var first = await ScanAsync(harness);
        Assert.Equal((250, 250, false), (first.PassPosition, first.PassScanned, first.FirstPassCompleted));
        Assert.Equal(250, (await RecordsAsync(harness)).Count);

        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();

        var done = await ScanAsync(harness);
        Assert.True(done.FirstPassCompleted);
        Assert.Equal(harness.Clock.GetUtcNow(), done.LastPassCompletedAt);
        Assert.Equal(600, (await RecordsAsync(harness)).Count);
        // Each query starts after the last id reached and never asks for more than the run has left.
        Assert.All(server.Queries, query => Assert.InRange(query.Top, 1, 250));
        Assert.Contains(server.Queries, query => query.Query.Contains("[System.Id] > 250", StringComparison.Ordinal));
        Assert.All(await harness.RunsAsync(), run => Assert.Equal(CollectorRun.Succeeded, run.Outcome));
    }

    [Fact]
    public async Task A_run_that_fails_partway_keeps_its_position_batch_by_batch()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Flaky");
        var server = new Server();
        server.Add(1, 1000, harness.Clock.GetUtcNow().AddDays(-3));
        var handler = server.Handler();
        var reads = 0;
        // The third read of 200 work items fails, after two have been stored.
        harness.Clients.Serve("Flaky", () => new FakeAdo((request, token) =>
            request.RequestUri!.AbsolutePath.EndsWith("/_apis/wit/workitems", StringComparison.Ordinal) && ++reads == 3
                ? Task.FromResult(FakeAdo.Json("{\"message\":\"boom\"}", HttpStatusCode.BadRequest))
                : new HttpMessageInvoker(handler, disposeHandler: false).SendAsync(request, token)));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Failed, Assert.Single(await harness.RunsAsync()).Outcome);
        var scan = await ScanAsync(harness);
        Assert.Equal((400, 400), (scan.PassPosition, scan.PassScanned));
        Assert.Equal(400, (await RecordsAsync(harness)).Count);
    }

    [Fact]
    public async Task A_run_stops_in_time_on_its_own_and_succeeds_with_partial_progress()
    {
        await using var harness = await CollectorHarness.StartAsync(
            new Dictionary<string, string?> { ["Collector:RunTimeoutSeconds"] = "6" },
            services =>
            {
                CollectorHarness.OnlyJobs()(services);
                services.AddSingleton<ICollectorJob, WorkItemsJob>();
            });
        await harness.AddProfileAsync("Slow");
        var server = new Server();
        server.Add(1, 2000, harness.Clock.GetUtcNow().AddDays(-3));
        var handler = server.Handler();
        // Each read of 200 work items takes 600 ms of the job's time (played by the clock, not waited for): 2,000
        // items would need 6 seconds, and the job stops starting reads at 4.5 seconds of its 6-second limit.
        harness.Clients.Serve("Slow", () => new FakeAdo(async (request, token) =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/_apis/wit/workitems", StringComparison.Ordinal))
            {
                harness.Clock.Elapse(TimeSpan.FromMilliseconds(600));
            }
            return await new HttpMessageInvoker(handler, disposeHandler: false).SendAsync(request, token);
        }));

        await harness.TickAsync();

        // The job stopped before the 6-second limit stopped it, kept its place, and the run is a success.
        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        var scan = await ScanAsync(harness);
        Assert.False(scan.FirstPassCompleted);
        // At most eight reads of 200 start before 4.5 seconds (fewer if the machine itself is slow).
        Assert.InRange(scan.PassPosition, 200, 1600);
        Assert.Equal(scan.PassPosition, (await RecordsAsync(harness)).Count);
    }

    [Fact]
    public async Task Projects_a_run_did_not_reach_are_recorded_as_not_counted_yet()
    {
        await using var harness = await CollectorHarness.StartAsync(
            new Dictionary<string, string?> { ["Collector:RunTimeoutSeconds"] = "2" },
            services =>
            {
                CollectorHarness.OnlyJobs()(services);
                services.AddSingleton<ICollectorJob, WorkItemsJob>();
            });
        await harness.AddProfileAsync("Slow");
        var server = new Server();
        server.Projects.Add("Payments");
        server.Add(1, 2000, harness.Clock.GetUtcNow().AddDays(-3));
        var handler = server.Handler();
        harness.Clients.Serve("Slow", () => new FakeAdo(async (request, token) =>
        {
            // Each batch takes 400 ms of the job's time (played by the clock), so the run's 1.5 seconds end in Platform.
            if (request.RequestUri!.AbsolutePath.EndsWith("/_apis/wit/workitems", StringComparison.Ordinal))
            {
                harness.Clock.Elapse(TimeSpan.FromMilliseconds(400));
            }
            return await new HttpMessageInvoker(handler, disposeHandler: false).SendAsync(request, token);
        }));

        await harness.TickAsync();

        // The run ran out of time in Platform and never reached Payments: Payments is known, not counted yet.
        var payments = await ScanAsync(harness, "Payments");
        Assert.False(payments.FirstPassCompleted);
        Assert.Equal(0, payments.PassScanned);
    }

    [Fact]
    public async Task A_project_gone_from_the_server_is_dropped_with_its_counts()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Shrinking");
        var server = new Server();
        server.Projects.Add("Retired");
        server.Add(1, 3, harness.Clock.GetUtcNow().AddDays(-3));
        server.Add(4, 6, harness.Clock.GetUtcNow().AddDays(-3), project: "Retired");
        harness.Clients.Serve("Shrinking", server.Handler);
        await harness.TickAsync();

        server.Projects.Remove("Retired");
        foreach (var id in new[] { 4, 5, 6 })
        {
            server.Items.Remove(id);
        }
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();

        Assert.Equal([1, 2, 3], (await RecordsAsync(harness)).Select(r => r.ItemId));
        Assert.DoesNotContain(await CountsAsync(harness), count => count.Project == "Retired");
        Assert.Equal(["Platform"], await ReadAsync(harness, db => db.WorkItemScans.Select(s => s.Project).ToListAsync(TestContext.Current.CancellationToken)));
        Assert.DoesNotContain(
            await ReadAsync(harness, db => db.WorkItemStateCategories.Select(c => c.Project).Distinct().ToListAsync(TestContext.Current.CancellationToken)),
            project => project == "Retired");
    }

    [Fact]
    public async Task A_completed_pass_drops_work_items_it_did_not_see()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Shrinking");
        var server = new Server();
        server.Add(1, 10, harness.Clock.GetUtcNow().AddDays(-3));
        harness.Clients.Serve("Shrinking", server.Handler);
        await harness.TickAsync();

        server.Items.Remove(4);
        server.Items.Remove(9);
        harness.Clock.Advance(TimeSpan.FromHours(25));
        await harness.TickAsync();

        Assert.Equal([1, 2, 3, 5, 6, 7, 8, 10], (await RecordsAsync(harness)).Select(r => r.ItemId));
    }

    [Fact]
    public async Task Between_passes_only_changed_work_items_are_read_with_time_precision()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Busy");
        var started = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Add(1, 10, started.AddDays(-3));
        harness.Clients.Serve("Busy", server.Handler);
        await harness.TickAsync();
        server.Queries.Clear();

        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        server.Items[3] = ("Platform", "Product Backlog Item", "Committed", harness.Clock.GetUtcNow().AddMinutes(-5));
        server.Add(11, 11, harness.Clock.GetUtcNow().AddMinutes(-2));
        await harness.TickAsync();

        var query = Assert.Single(server.Queries);
        Assert.True(query.TimePrecision);
        Assert.Contains("[System.ChangedDate] >= ", query.Query, StringComparison.Ordinal);
        var records = await RecordsAsync(harness);
        Assert.Equal("Committed", records.Single(r => r.ItemId == 3).State);
        Assert.Contains(records, r => r.ItemId == 11);
        // Unchanged items keep the pass that last saw them, so the next pass judges them correctly.
        Assert.True((await ScanAsync(harness)).FirstPassCompleted);
    }

    [Fact]
    public async Task A_work_item_moved_to_another_project_follows_it()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Moving");
        var server = new Server();
        server.Projects.Add("Payments");
        server.Add(1, 3, harness.Clock.GetUtcNow().AddDays(-3));
        harness.Clients.Serve("Moving", server.Handler);
        await harness.TickAsync();

        server.Items[2] = ("Payments", "Product Backlog Item", "New", harness.Clock.GetUtcNow().AddMinutes(1));
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();

        var records = await RecordsAsync(harness);
        Assert.Equal(3, records.Count);
        Assert.Equal("Payments", records.Single(r => r.ItemId == 2).Project);
    }

    [Fact]
    public async Task State_categories_are_stored_per_project_and_type_whatever_their_names()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Custom");
        harness.Clients.Serve("Custom", new Server().Handler);

        await harness.TickAsync();

        var categories = await ReadAsync(harness, db => db.WorkItemStateCategories.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(7, categories.Count);
        Assert.Equal("InProgress", categories.Single(c => c.Type == "Change Request" && c.State == "Ready for QA").Category);
        // A category AdoPulse has never heard of is kept as the server sent it.
        Assert.Equal("OnHold", categories.Single(c => c.State == "Parked").Category);
    }

    /// <summary>A stand-in for another way of counting (F-044): writes one count row per project it is asked for.</summary>
    private sealed class FixedCounts : IWorkItemCountSource
    {
        public List<string> Asked { get; } = [];

        /// <summary>Registered under the scan's name, so it replaces the scan.</summary>
        public string Name => WiqlScanCountSource.SourceName;

        public async Task<int> RefreshAsync(CollectorJobContext context, string project, Func<bool> outOfTime, CancellationToken cancellationToken)
        {
            Asked.Add(project);
            context.Db.WorkItemCounts.Add(new WorkItemCount
            {
                ProfileId = context.Profile.Id,
                Collection = context.Collection,
                Project = project,
                Type = "Epic",
                State = "New",
                Count = 42,
                ComputedAt = context.Now,
            });
            await context.Db.SaveChangesAsync(cancellationToken);
            return 0;
        }
    }

    [Fact]
    public async Task Counts_come_from_the_registered_count_source_so_another_source_can_replace_the_scan()
    {
        var source = new FixedCounts();
        await using var harness = await CollectorHarness.StartAsync(
            new Dictionary<string, string?>(),
            services =>
            {
                CollectorHarness.OnlyJobs()(services);
                services.AddSingleton<IWorkItemCountSource>(source);
                services.AddSingleton<ICollectorJob, WorkItemsJob>();
            });
        await harness.AddProfileAsync("Other");
        var server = new Server();
        server.Add(1, 4, harness.Clock.GetUtcNow().AddDays(-3));
        harness.Clients.Serve("Other", server.Handler);

        await harness.TickAsync();

        Assert.Equal(["Platform"], source.Asked);
        Assert.Empty(server.Queries);
        Assert.Equal([("Platform", "Epic", "New", 42)], (await CountsAsync(harness)).Select(c => (c.Project, c.Type, c.State, c.Count)));
        // The job still tracks the projects and their state categories, whatever the source.
        Assert.False((await ScanAsync(harness)).FirstPassCompleted);
        Assert.NotEmpty(await ReadAsync(harness, db => db.WorkItemStateCategories.ToListAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Counts_by_type_and_state_are_computed_after_each_run()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Counted");
        var server = new Server();
        server.Add(1, 4, harness.Clock.GetUtcNow().AddDays(-3));
        server.Add(5, 6, harness.Clock.GetUtcNow().AddDays(-3), type: "Change Request", state: "Ready for QA");
        harness.Clients.Serve("Counted", server.Handler);

        await harness.TickAsync();

        Assert.Equal(
            [("Platform", "Change Request", "Ready for QA", 2), ("Platform", "Product Backlog Item", "New", 4)],
            (await CountsAsync(harness)).Select(c => (c.Project, c.Type, c.State, c.Count)));
    }

    [Theory]
    [InlineData("notPermitted")]
    [InlineData("notAvailable")]
    public async Task A_profile_without_work_items_is_skipped(string status)
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("NoWorkItems", null, new ProbeArea { Area = "workItems", Status = status });

        await harness.TickAsync();

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal(CollectorRun.Skipped, run.Outcome);
        Assert.Contains("Work items are not", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Is_registered_every_15_minutes_by_default_with_its_own_settings()
    {
        await using var harness = await CollectorHarness.StartAsync(new Dictionary<string, string?>
        {
            ["Collector:Jobs:WorkItems:IntervalSeconds"] = "600",
        });

        var job = harness.Services.GetServices<ICollectorJob>().Single(candidate => candidate.Name == "workItems");
        var defaults = new CollectorOptions().Jobs.WorkItems;

        Assert.Equal((true, 900, 20_000), (defaults.Enabled, defaults.IntervalSeconds, defaults.MaxItemsPerProjectPerRun));
        Assert.Equal(600, job.Settings.IntervalSeconds);
    }

    [Theory]
    [InlineData("IntervalSeconds", 9)]
    [InlineData("IntervalSeconds", 3601)]
    [InlineData("MaxItemsPerProjectPerRun", 199)]
    public void Refuses_settings_out_of_range(string setting, int value)
    {
        var options = new CollectorOptions();
        if (setting == "IntervalSeconds")
        {
            options.Jobs.WorkItems.IntervalSeconds = value;
        }
        else
        {
            options.Jobs.WorkItems.MaxItemsPerProjectPerRun = value;
        }

        var result = new CollectorOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains($"Collector:Jobs:WorkItems:{setting}", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Counts_the_mocks_work_items_with_their_categories()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            ApplicationName = typeof(MockHost).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MockAdo:Pat"] = Pat,
            ["MockAdo:AdminKey"] = "example-admin-key-for-work-item-tests",
            ["MockAdo:Scenario"] = "default",
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        MockHost.ConfigureServices(builder);
        await using var mock = builder.Build();
        MockHost.ConfigurePipeline(mock);
        await mock.StartAsync(TestContext.Current.CancellationToken);
        var url = new Uri(mock.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single() + "/");

        await using var harness = await StartAsync();
        harness.Clock.Advance(DateTimeOffset.UtcNow - harness.Clock.GetUtcNow());
        await harness.AddProfileAsync("Mock");
        harness.Clients.Serve("Mock", _ => AdoClient.Create(new AdoConnection { BaseUrl = url, AuthMode = AdoAuthMode.Pat, Secret = Pat }));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        var counts = await CountsAsync(harness);
        var records = await RecordsAsync(harness);
        Assert.NotEmpty(counts);
        Assert.Equal(records.Count, counts.Sum(c => c.Count));
        Assert.Contains(counts, c => c.Type == "User Story");
        var categories = await ReadAsync(harness, db => db.WorkItemStateCategories.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken));
        Assert.Contains(categories, c => c.Type == "Bug" && c.State == "Resolved" && c.Category == "Resolved");
        Assert.All(await ReadAsync(harness, db => db.WorkItemScans.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken)),
            scan => Assert.True(scan.FirstPassCompleted));
        await mock.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Counts_the_mocks_work_items_through_analytics_and_agree_with_wiql()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            ApplicationName = typeof(MockHost).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MockAdo:Pat"] = Pat,
            ["MockAdo:AdminKey"] = "example-admin-key-for-work-item-tests",
            ["MockAdo:Scenario"] = "default",
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        MockHost.ConfigureServices(builder);
        await using var mock = builder.Build();
        MockHost.ConfigurePipeline(mock);
        await mock.StartAsync(TestContext.Current.CancellationToken);
        var url = new Uri(mock.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single() + "/");

        await using var harness = await StartAsync();
        harness.Clock.Advance(DateTimeOffset.UtcNow - harness.Clock.GetUtcNow());
        await harness.AddProfileAsync("Mock", null, new ProbeArea { Area = "analytics", Status = "available" });
        harness.Clients.Serve("Mock", _ => AdoClient.Create(new AdoConnection { BaseUrl = url, AuthMode = AdoAuthMode.Pat, Secret = Pat }));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        var scans = await ReadAsync(harness, db => db.WorkItemScans.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken));
        Assert.All(scans, scan => Assert.Equal(("analytics", true), (scan.Source, scan.FirstPassCompleted)));
        Assert.Empty(await RecordsAsync(harness));
        var counts = await CountsAsync(harness);
        Assert.Contains(counts, c => c.Type == "User Story");
        // The same totals WIQL finds (states may move between the two reads; totals do not, as nothing is deleted).
        using var client = AdoClient.Create(new AdoConnection { BaseUrl = url, AuthMode = AdoAuthMode.Pat, Secret = Pat });
        foreach (var project in scans.Select(scan => scan.Project))
        {
            var ids = await client.QueryWiqlAsync("DefaultCollection", project,
                "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project", 20_000, false, TestContext.Current.CancellationToken);
            Assert.InRange(counts.Where(c => c.Project == project).Sum(c => c.Count), ids.Count - 1, ids.Count);
        }
        await mock.StopAsync(TestContext.Current.CancellationToken);
    }
}
