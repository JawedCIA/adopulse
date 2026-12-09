using System.Globalization;
using System.Net;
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

/// <summary>F-067 criterion 2: the environments job.</summary>
public sealed class EnvironmentsJobTests
{
    private const string Pat = "example-pat-for-environment-tests";

    private sealed record Record(long Id, int Environment, DateTimeOffset? Finished, string? Result = "succeeded", string Pipeline = "Payments deploy");

    private sealed record Release(int Id, int Stage, string Status, DateTimeOffset? Started, DateTimeOffset? Completed = null);

    /// <summary>One project "Payments" with environments; records listed newest first (or oldest first), paged with top.</summary>
    private sealed class Server
    {
        public Dictionary<int, string> Environments { get; } = new() { [4] = "Dev", [5] = "Production" };

        public List<Record> Records { get; } = [];

        public HashSet<int> Failing { get; } = [];

        public bool OldestFirst { get; set; }

        public List<string> Pages { get; } = [];

        /// <summary>The classic release pipeline's stages (id, name, rank); none means the project has no release pipeline.</summary>
        public List<(int Id, string Name, int Rank)> Stages { get; } = [];

        public List<Release> Releases { get; } = [];

        public bool ReleasesFail { get; set; }

        public bool EnvironmentsFail { get; set; }

        /// <summary>The minStartedTime of each deployments request.</summary>
        public List<DateTimeOffset> ReleaseReads { get; } = [];

        private string ReleaseJson(Release release)
        {
            var stage = Stages.Single(candidate => candidate.Id == release.Stage);
            return $"{{\"id\":{release.Id},\"definitionEnvironmentId\":{release.Stage},\"attempt\":1,\"deploymentStatus\":\"{release.Status}\"," +
                "\"releaseDefinition\":{\"id\":7,\"name\":\"Payments Release\"}," +
                $"\"releaseEnvironment\":{{\"id\":{release.Id + 5000},\"name\":\"{stage.Name}\"}},\"release\":{{\"id\":{release.Id},\"name\":\"Release-{release.Id}\"}}" +
                (release.Started is { } started ? $",\"queuedOn\":\"{started.AddMinutes(-2):O}\",\"startedOn\":\"{started:O}\"" : "") +
                (release.Completed is { } completed ? $",\"completedOn\":\"{completed:O}\"" : "") + "}";
        }

        private static string Json(Record record) =>
            $"{{\"id\":{record.Id},\"environmentId\":{record.Environment},\"definition\":{{\"id\":12,\"name\":\"{record.Pipeline}\"}}," +
            $"\"owner\":{{\"id\":7,\"name\":\"20261121.7\"}},\"stageName\":\"Deploy\",\"jobName\":\"Deploy\"" +
            (record.Result is { } result ? $",\"result\":\"{result}\"" : "") +
            (record.Finished is { } finished
                ? $",\"queueTime\":\"{finished.AddMinutes(-12):O}\",\"startTime\":\"{finished.AddMinutes(-10):O}\",\"finishTime\":\"{finished:O}\""
                : "") + "}";

        public FakeAdo Handler() => new((request, _) =>
        {
            var uri = request.RequestUri!;
            var path = Uri.UnescapeDataString(uri.AbsolutePath);
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            if (path.EndsWith("/_apis/projects", StringComparison.Ordinal))
            {
                return Task.FromResult(FakeAdo.Json($"{{\"count\":1,\"value\":[{{\"id\":\"{Guid.Empty}\",\"name\":\"Payments\"}}]}}"));
            }
            if (path.EndsWith("/Payments/_apis/distributedtask/environments", StringComparison.Ordinal))
            {
                if (EnvironmentsFail)
                {
                    return Task.FromResult(FakeAdo.Json("{\"message\":\"denied\"}", HttpStatusCode.Forbidden));
                }
                var list = string.Join(',', Environments.Select(environment => $"{{\"id\":{environment.Key},\"name\":\"{environment.Value}\"}}"));
                return Task.FromResult(FakeAdo.Json($"{{\"count\":{Environments.Count},\"value\":[{list}]}}"));
            }
            if (path.EndsWith("/environmentdeploymentrecords", StringComparison.Ordinal))
            {
                var environment = int.Parse(path.Split('/')[^2], CultureInfo.InvariantCulture);
                if (Failing.Contains(environment))
                {
                    return Task.FromResult(FakeAdo.Json("{\"message\":\"denied\"}", HttpStatusCode.Forbidden));
                }
                var top = int.Parse(query["top"]!, CultureInfo.InvariantCulture);
                var skip = query["continuationToken"] is { } token ? int.Parse(token, CultureInfo.InvariantCulture) : 0;
                lock (Pages)
                {
                    Pages.Add($"{environment}:{skip}");
                }
                var all = Records.Where(record => record.Environment == environment);
                var ordered = (OldestFirst ? all.OrderBy(record => record.Id) : all.OrderByDescending(record => record.Id)).ToList();
                var page = ordered.Skip(skip).Take(top).Select(Json).ToList();
                var next = skip + top < ordered.Count ? (skip + top).ToString(CultureInfo.InvariantCulture) : null;
                return Task.FromResult(FakeAdo.Json($"{{\"count\":{page.Count},\"value\":[{string.Join(',', page)}]}}", continuationToken: next));
            }
            if (path.EndsWith("/Payments/_apis/release/definitions", StringComparison.Ordinal))
            {
                if (ReleasesFail)
                {
                    return Task.FromResult(FakeAdo.Json("{\"message\":\"denied\"}", HttpStatusCode.Forbidden));
                }
                var stages = string.Join(',', Stages.Select(stage => $"{{\"id\":{stage.Id},\"name\":\"{stage.Name}\",\"rank\":{stage.Rank}}}"));
                return Task.FromResult(FakeAdo.Json(Stages.Count == 0
                    ? "{\"count\":0,\"value\":[]}"
                    : $"{{\"count\":1,\"value\":[{{\"id\":7,\"name\":\"Payments Release\",\"environments\":[{stages}]}}]}}"));
            }
            if (path.EndsWith("/Payments/_apis/release/deployments", StringComparison.Ordinal))
            {
                var min = DateTimeOffset.Parse(query["minStartedTime"]!, CultureInfo.InvariantCulture);
                var top = int.Parse(query["$top"]!, CultureInfo.InvariantCulture);
                Assert.Equal("ascending", query["queryOrder"]);
                lock (ReleaseReads)
                {
                    ReleaseReads.Add(min);
                }
                var page = Releases.Where(release => release.Started >= min).OrderBy(release => release.Started).ThenBy(release => release.Id)
                    .Take(top).Select(ReleaseJson).ToList();
                return Task.FromResult(FakeAdo.Json($"{{\"count\":{page.Count},\"value\":[{string.Join(',', page)}]}}"));
            }
            return Task.FromResult(FakeAdo.Json("{\"message\":\"no route\"}", HttpStatusCode.NotFound));
        });
    }

    private static Task<CollectorHarness> StartAsync(Dictionary<string, string?>? settings = null) =>
        CollectorHarness.StartAsync(settings ?? [], services =>
        {
            CollectorHarness.OnlyJobs()(services);
            services.AddSingleton<ICollectorJob, EnvironmentsJob>();
        });

    private static async Task<List<EnvironmentDeployment>> StoredAsync(CollectorHarness harness)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().EnvironmentDeployments.AsNoTracking()
            .OrderBy(deployment => deployment.RecordId).ToListAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<ReleaseScan?> ReleaseScanAsync(CollectorHarness harness)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().ReleaseScans.AsNoTracking()
            .SingleOrDefaultAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<List<EnvironmentScan>> ScansAsync(CollectorHarness harness)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().EnvironmentScans.AsNoTracking()
            .OrderBy(scan => scan.EnvironmentId).ToListAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_first_run_keeps_finished_deployments_of_the_last_90_days_with_their_pipeline_stage_result_and_times()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Deploys");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Records.Add(new Record(31, 5, now.AddMinutes(-1), Result: null));
        server.Records.Add(new Record(30, 5, null, Result: null));
        server.Records.Add(new Record(29, 5, now.AddHours(-1), "failed", Pipeline: new string('p', 300)));
        server.Records.Add(new Record(28, 4, now.AddDays(-2), "succeededWithIssues"));
        server.Records.Add(new Record(27, 4, now.AddDays(-89)));
        server.Records.Add(new Record(26, 4, now.AddDays(-91)));
        server.Records.Add(new Record(25, 4, now.AddDays(-95)));
        harness.Clients.Serve("Deploys", server.Handler);

        await harness.TickAsync();

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal((CollectorRun.Succeeded, 3), (run.Outcome, run.ItemCount));
        var stored = await StoredAsync(harness);
        Assert.Equal([27L, 28, 29], stored.Select(deployment => deployment.RecordId));
        var failed = stored.Single(deployment => deployment.RecordId == 29);
        Assert.Equal(("Payments", 5, "Production", (int?)12, 256, "Deploy", "failed"),
            (failed.Project, failed.EnvironmentId, failed.Environment, failed.PipelineId, failed.Pipeline.Length, failed.StageName, failed.Result));
        Assert.Equal(((DateTimeOffset?)now.AddHours(-1).AddMinutes(-12), (DateTimeOffset?)now.AddHours(-1).AddMinutes(-10), now.AddHours(-1)),
            (failed.QueueTime, failed.StartTime, failed.FinishTime));
        var scans = await ScansAsync(harness);
        Assert.Equal([("Dev", false, (DateTimeOffset?)now), ("Production", false, now)], scans.Select(scan => (scan.Environment, scan.BacklogOpen, scan.ReadAt)));
    }

    [Fact]
    public async Task Later_runs_read_only_new_records_stopping_at_a_page_that_holds_none()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Later");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        for (var id = 1; id <= 250; id++)
        {
            server.Records.Add(new Record(id, 4, now.AddHours(-300 + id)));
        }
        harness.Clients.Serve("Later", server.Handler);
        await harness.TickAsync();
        server.Pages.Clear();

        server.Records.Add(new Record(251, 4, now.AddMinutes(10)));
        server.Records.Add(new Record(252, 4, null, Result: null));
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();

        Assert.Equal(251, (await StoredAsync(harness)).Count);
        // The newest page held one new record, so the next was read; it held none, so the read stopped.
        Assert.Equal(["4:0", "4:100", "5:0"], server.Pages);
        Assert.Equal(1, (await harness.RunsAsync()).OrderBy(run => run.StartedAt).Last().ItemCount);
    }

    [Fact]
    public async Task Records_stored_in_one_run_are_capped_and_the_rest_come_next_time()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:Jobs:Environments:MaxRecordsPerRun"] = "200" });
        await harness.AddProfileAsync("Busy");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        for (var id = 1; id <= 450; id++)
        {
            server.Records.Add(new Record(id, 4, now.AddHours(-500 + id)));
        }
        harness.Clients.Serve("Busy", server.Handler);

        await harness.TickAsync();
        Assert.Equal(200, (await StoredAsync(harness)).Count);
        Assert.True((await ScansAsync(harness)).Single(scan => scan.EnvironmentId == 4).BacklogOpen);

        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();
        Assert.Equal(400, (await StoredAsync(harness)).Count);

        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();
        Assert.Equal(450, (await StoredAsync(harness)).Count);
        Assert.False((await ScansAsync(harness)).Single(scan => scan.EnvironmentId == 4).BacklogOpen);
    }

    [Fact]
    public async Task A_caught_up_environment_cut_short_by_the_cap_reopens_its_backlog_and_finishes_it_next_time()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:Jobs:Environments:MaxRecordsPerRun"] = "200" });
        await harness.AddProfileAsync("Burst");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Records.Add(new Record(1, 4, now.AddHours(-1)));
        harness.Clients.Serve("Burst", server.Handler);
        await harness.TickAsync();
        Assert.False((await ScansAsync(harness)).Single(scan => scan.EnvironmentId == 4).BacklogOpen);

        for (var id = 2; id <= 451; id++)
        {
            server.Records.Add(new Record(id, 4, now.AddMinutes(id / 100.0)));
        }
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();
        Assert.Equal(201, (await StoredAsync(harness)).Count);
        Assert.True((await ScansAsync(harness)).Single(scan => scan.EnvironmentId == 4).BacklogOpen);

        // The newest 200 are stored, so the top pages hold nothing new: only the open backlog reads on past them.
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();
        Assert.Equal(401, (await StoredAsync(harness)).Count);
    }

    [Fact]
    public async Task Records_that_do_not_come_newest_first_are_read_to_the_end_not_stopped_at_a_known_page()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Unordered");
        var now = harness.Clock.GetUtcNow();
        var server = new Server { OldestFirst = true };
        for (var id = 1; id <= 150; id++)
        {
            server.Records.Add(new Record(id, 4, now.AddHours(-200 + id)));
        }
        harness.Clients.Serve("Unordered", server.Handler);
        await harness.TickAsync();

        server.Records.Add(new Record(151, 4, now.AddMinutes(5)));
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();

        Assert.Equal(151, (await StoredAsync(harness)).Count);
    }

    [Fact]
    public async Task An_environment_that_cannot_be_read_is_skipped_and_the_others_are_stored()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Partial");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Failing.Add(4);
        server.Records.Add(new Record(2, 4, now.AddHours(-2)));
        server.Records.Add(new Record(3, 5, now.AddHours(-1)));
        harness.Clients.Serve("Partial", server.Handler);

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.Equal([3L], (await StoredAsync(harness)).Select(deployment => deployment.RecordId));
        var scans = await ScansAsync(harness);
        Assert.Equal([(4, (DateTimeOffset?)null, true), (5, now, false)], scans.Select(scan => (scan.EnvironmentId, scan.ReadAt, scan.BacklogOpen)));
    }

    [Fact]
    public async Task A_renamed_environment_keeps_its_records_under_its_new_name()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Renamed");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Records.Add(new Record(2, 5, now.AddHours(-2)));
        harness.Clients.Serve("Renamed", server.Handler);
        await harness.TickAsync();

        server.Environments[5] = "Prod";
        server.Records.Add(new Record(3, 5, now.AddMinutes(5)));
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();

        Assert.Equal("Prod", (await ScansAsync(harness)).Single(scan => scan.EnvironmentId == 5).Environment);
        Assert.Equal(["Prod", "Prod"], (await StoredAsync(harness)).Select(deployment => deployment.Environment));
    }

    [Fact]
    public async Task Classic_release_deployments_of_the_last_90_days_are_stored_by_stage_with_its_order_and_pipeline()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Classic");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Environments.Clear();
        server.Stages.AddRange([(42, "Dev", 1), (43, "PROD", 2)]);
        server.Releases.Add(new Release(1, 42, "succeeded", now.AddDays(-91), now.AddDays(-91).AddMinutes(10)));
        server.Releases.Add(new Release(2, 42, "Succeeded", now.AddDays(-3), now.AddDays(-3).AddMinutes(10)));
        server.Releases.Add(new Release(3, 43, "partiallySucceeded", now.AddDays(-2), now.AddDays(-2).AddMinutes(10)));
        server.Releases.Add(new Release(4, 43, "failed", now.AddDays(-1), now.AddDays(-1).AddMinutes(10)));
        server.Releases.Add(new Release(5, 43, "notDeployed", null));
        server.Releases.Add(new Release(6, 42, "inProgress", now.AddMinutes(-5)));
        server.Releases.Add(new Release(7, 43, "succeeded", now.AddMinutes(-3), now.AddMinutes(-1)));
        // Running for two days: given up, it does not hold the position back.
        server.Releases.Add(new Release(8, 43, "inProgress", now.AddDays(-2)));
        harness.Clients.Serve("Classic", server.Handler);

        await harness.TickAsync();

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal((CollectorRun.Succeeded, 4), (run.Outcome, run.ItemCount));
        Assert.Equal(now.AddDays(-90), server.ReleaseReads[0]);
        var stored = await StoredAsync(harness);
        Assert.Equal([(2L, 42, "Dev", "succeeded"), (3L, 43, "PROD", "partiallySucceeded"), (4L, 43, "PROD", "failed"), (7L, 43, "PROD", "succeeded")],
            stored.Select(deployment => (deployment.RecordId, deployment.EnvironmentId, deployment.Environment, deployment.Result)));
        Assert.All(stored, deployment => Assert.Equal((EnvironmentKinds.Release, "Payments Release", (int?)7, "Payments"),
            (deployment.Kind, deployment.Pipeline, deployment.PipelineId, deployment.Project)));
        Assert.Equal(now.AddDays(-2).AddMinutes(10), stored[1].FinishTime);
        var stages = (await ScansAsync(harness)).Where(scan => scan.Kind == EnvironmentKinds.Release).ToList();
        Assert.Equal([("Dev", (int?)1, "Payments Release"), ("PROD", 2, "Payments Release")],
            stages.Select(scan => (scan.Environment, scan.Rank, scan.ReleasePipeline)));
        // The running deployment holds the position, though a later one was read, so the next run reads it again.
        var position = await ReleaseScanAsync(harness);
        Assert.Equal(((DateTimeOffset?)now.AddMinutes(-5), (DateTimeOffset?)now), (position?.ReadFrom, position?.ReadAt));
    }

    [Fact]
    public async Task Later_runs_read_on_from_the_position_and_store_a_deployment_once_it_finishes()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Running");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Environments.Clear();
        server.Stages.Add((42, "Dev", 1));
        server.Releases.Add(new Release(1, 42, "succeeded", now.AddHours(-3), now.AddHours(-3).AddMinutes(10)));
        server.Releases.Add(new Release(2, 42, "inProgress", now.AddMinutes(-5)));
        server.Releases.Add(new Release(4, 42, "succeeded", now.AddMinutes(-2), now.AddMinutes(-1)));
        harness.Clients.Serve("Running", server.Handler);
        await harness.TickAsync();

        server.Releases[1] = server.Releases[1] with { Status = "succeeded", Completed = now.AddMinutes(5) };
        server.Releases.Add(new Release(3, 42, "failed", now.AddMinutes(6), now.AddMinutes(8)));
        server.ReleaseReads.Clear();
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();

        // Deployment 4 is read again from the held position and stored only once.
        Assert.Equal([1L, 2, 3, 4], (await StoredAsync(harness)).Select(deployment => deployment.RecordId));
        Assert.Equal(now.AddMinutes(-5), server.ReleaseReads[0]);
        Assert.Equal(now.AddMinutes(6), (await ReleaseScanAsync(harness))!.ReadFrom);
    }

    [Fact]
    public async Task A_deployment_marked_finished_without_a_completion_time_is_not_stored_yet()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("NoEnd");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Environments.Clear();
        server.Stages.Add((42, "Dev", 1));
        server.Releases.Add(new Release(1, 42, "succeeded", now.AddHours(-1)));
        harness.Clients.Serve("NoEnd", server.Handler);

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.Empty(await StoredAsync(harness));
        Assert.Equal(now.AddHours(-1), (await ReleaseScanAsync(harness))!.ReadFrom);
    }

    [Fact]
    public async Task A_yaml_environment_and_a_classic_stage_with_the_same_id_stay_apart_run_after_run()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("SameId");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Environments.Remove(5);
        server.Stages.Add((4, "PROD", 1));
        server.Records.Add(new Record(10, 4, now.AddHours(-2)));
        server.Releases.Add(new Release(10, 4, "failed", now.AddHours(-1), now.AddMinutes(-50)));
        harness.Clients.Serve("SameId", server.Handler);

        await harness.TickAsync();
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();

        Assert.All(await harness.RunsAsync(), run => Assert.Equal(CollectorRun.Succeeded, run.Outcome));
        Assert.Equal([(EnvironmentKinds.Release, "PROD"), (EnvironmentKinds.Yaml, "Dev")],
            (await ScansAsync(harness)).Select(scan => (scan.Kind, scan.Environment)).Order());
        Assert.Equal([(EnvironmentKinds.Release, "PROD", "failed"), (EnvironmentKinds.Yaml, "Dev", "succeeded")],
            (await StoredAsync(harness)).Select(deployment => (deployment.Kind, deployment.Environment, deployment.Result)).Order());
    }

    [Fact]
    public async Task Release_deployments_are_read_a_page_at_a_time_moving_the_start_time_on()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Pages");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Environments.Clear();
        server.Stages.Add((42, "Dev", 1));
        for (var id = 1; id <= 250; id++)
        {
            server.Releases.Add(new Release(id, 42, "succeeded", now.AddHours(-300 + id), now.AddHours(-300 + id).AddMinutes(10)));
        }
        // Two deployments share a start time across the first page's end: neither is lost or stored twice.
        server.Releases.Add(new Release(1000, 42, "succeeded", now.AddHours(-300 + 100), now.AddHours(-200).AddMinutes(11)));
        harness.Clients.Serve("Pages", server.Handler);

        await harness.TickAsync();

        Assert.Equal(251, (await StoredAsync(harness)).Count);
        // Pages of 100: the first ends at deployment 100, the second (100, 1000, 101 to 198) at 198, and the third is the last.
        Assert.Equal([now.AddDays(-90), now.AddHours(-200), now.AddHours(-102)], server.ReleaseReads);
    }

    [Fact]
    public async Task Yaml_and_classic_deployments_each_have_their_own_cap_per_run()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:Jobs:Environments:MaxRecordsPerRun"] = "200" });
        await harness.AddProfileAsync("Both");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Stages.Add((42, "Dev", 1));
        for (var id = 1; id <= 300; id++)
        {
            server.Records.Add(new Record(id, 4, now.AddHours(-400 + id)));
            server.Releases.Add(new Release(id, 42, "succeeded", now.AddHours(-400 + id), now.AddHours(-400 + id).AddMinutes(10)));
        }
        harness.Clients.Serve("Both", server.Handler);

        await harness.TickAsync();

        var stored = await StoredAsync(harness);
        Assert.Equal(200, stored.Count(deployment => deployment.Kind == EnvironmentKinds.Yaml));
        Assert.Equal(200, stored.Count(deployment => deployment.Kind == EnvironmentKinds.Release));
        Assert.Equal(400, Assert.Single(await harness.RunsAsync()).ItemCount);
    }

    [Fact]
    public async Task A_project_without_a_release_pipeline_is_not_asked_for_deployments_and_a_refused_release_read_skips_only_releases()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Mixed");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Records.Add(new Record(2, 4, now.AddHours(-2)));
        harness.Clients.Serve("Mixed", server.Handler);
        await harness.TickAsync();
        Assert.Empty(server.ReleaseReads);

        server.ReleasesFail = true;
        server.Records.Add(new Record(3, 4, now.AddMinutes(5)));
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();

        Assert.All(await harness.RunsAsync(), run => Assert.Equal(CollectorRun.Succeeded, run.Outcome));
        Assert.Equal([2L, 3], (await StoredAsync(harness)).Select(deployment => deployment.RecordId));

        // The other way round: environments refused, releases still read.
        server.ReleasesFail = false;
        server.EnvironmentsFail = true;
        server.Stages.Add((42, "Dev", 1));
        server.Releases.Add(new Release(50, 42, "succeeded", now.AddHours(-1), now.AddMinutes(-50)));
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();

        Assert.Contains(await StoredAsync(harness), deployment => deployment.Kind == EnvironmentKinds.Release && deployment.RecordId == 50);
    }

    [Fact]
    public async Task A_run_stops_reading_in_time_and_succeeds()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:RunTimeoutSeconds"] = "6" });
        await harness.AddProfileAsync("Slow");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        for (var id = 1; id <= 900; id++)
        {
            server.Records.Add(new Record(id, 4, now.AddHours(-1000 + id)));
        }
        var handler = server.Handler();
        // Each page takes 1.5 seconds of the job's time (played by the clock): the job starts pages at 0, 1.5, and 3 and stops at 4.5, inside the 6-second limit.
        harness.Clients.Serve("Slow", () => new FakeAdo(async (request, token) =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/environmentdeploymentrecords", StringComparison.Ordinal))
            {
                harness.Clock.Elapse(TimeSpan.FromSeconds(1.5));
            }
            return await new HttpMessageInvoker(handler, disposeHandler: false).SendAsync(request, token);
        }));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.InRange(server.Pages.Count, 1, 3);
        Assert.True((await ScansAsync(harness)).Single(scan => scan.EnvironmentId == 4).BacklogOpen);
    }

    [Theory]
    [InlineData("notPermitted")]
    [InlineData("notAvailable")]
    public async Task A_profile_without_pipelines_is_skipped(string status)
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("NoBuild", null, new ProbeArea { Area = "build", Status = status });

        await harness.TickAsync();

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal(CollectorRun.Skipped, run.Outcome);
        Assert.Contains("Pipelines are not", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Is_registered_every_15_minutes_by_default_with_its_own_settings()
    {
        await using var harness = await CollectorHarness.StartAsync(new Dictionary<string, string?>
        {
            ["Collector:Jobs:Environments:IntervalSeconds"] = "600",
        });

        var job = harness.Services.GetServices<ICollectorJob>().Single(candidate => candidate.Name == "environments");
        var defaults = new CollectorOptions().Jobs.Environments;

        Assert.Equal((true, 900, 5000), (defaults.Enabled, defaults.IntervalSeconds, defaults.MaxRecordsPerRun));
        Assert.Equal(600, job.Settings.IntervalSeconds);
        var options = new CollectorOptions();
        options.Jobs.Environments.MaxRecordsPerRun = 199;
        Assert.Contains("Collector:Jobs:Environments:MaxRecordsPerRun", new CollectorOptionsValidator().Validate(null, options).FailureMessage, StringComparison.Ordinal);
        options = new CollectorOptions();
        options.Jobs.Environments.IntervalSeconds = 5;
        Assert.Contains("Collector:Jobs:Environments:IntervalSeconds", new CollectorOptionsValidator().Validate(null, options).FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reads_the_mocks_environments_and_deployments()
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
            ["MockAdo:AdminKey"] = "example-admin-key-for-environment-tests",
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
        var stored = await StoredAsync(harness);
        // The mock's 90 days of YAML deployments (about two an hour per project in Dev) fill the first run's cap of
        // 5000; classic releases have a cap of their own, so the second project's release pipeline is read in full.
        var yaml = stored.Where(deployment => deployment.Kind == EnvironmentKinds.Yaml).ToList();
        var classic = stored.Where(deployment => deployment.Kind == EnvironmentKinds.Release).ToList();
        Assert.Equal(5000, yaml.Count);
        Assert.Equal(["Dev", "Test"], yaml.Select(deployment => deployment.Environment).Distinct().Order());
        Assert.Equal(["Dev", "Production", "Test"], classic.Select(deployment => deployment.Environment).Distinct().Order());
        Assert.All(classic, deployment => Assert.Equal(("Payments", "Payments Release"), (deployment.Project, deployment.Pipeline)));
        Assert.True(stored.Count(deployment => deployment.Environment == "Dev") > stored.Count(deployment => deployment.Environment == "Test"));
        Assert.All(stored, deployment => Assert.True(deployment.FinishTime >= harness.Clock.GetUtcNow().AddDays(-90)));
        await mock.StopAsync(TestContext.Current.CancellationToken);
    }
}
