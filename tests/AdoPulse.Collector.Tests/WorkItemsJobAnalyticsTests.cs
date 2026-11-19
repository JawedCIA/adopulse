using System.Net;
using AdoPulse.Collector.Jobs;
using AdoPulse.Collector.Tests.Support;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Collector.Tests;

/// <summary>F-044 criteria 2 and 3: work item counts from Analytics, and choosing the source.</summary>
public sealed partial class WorkItemsJobTests
{
    private static ProbeArea Analytics(string status) => new() { Area = "analytics", Status = status };

    private static Server TwoTypes(CollectorHarness harness)
    {
        var server = new Server();
        server.Add(1, 4, harness.Clock.GetUtcNow().AddDays(-3));
        server.Add(5, 6, harness.Clock.GetUtcNow().AddDays(-3), type: "Change Request", state: "Ready for QA");
        return server;
    }

    [Fact]
    public async Task With_analytics_available_one_aggregated_query_counts_the_project_complete_in_one_run()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Analytics", null, Analytics("available"));
        var server = TwoTypes(harness);
        harness.Clients.Serve("Analytics", server.Handler);

        await harness.TickAsync();

        Assert.Equal(["Platform|groupby((WorkItemType, State), aggregate($count as Count))"], server.ODataQueries);
        Assert.Empty(server.Queries);
        Assert.Equal(
            [("Platform", "Change Request", "Ready for QA", 2), ("Platform", "Product Backlog Item", "New", 4)],
            (await CountsAsync(harness)).Select(c => (c.Project, c.Type, c.State, c.Count)));
        var scan = await ScanAsync(harness);
        Assert.Equal(("analytics", true, harness.Clock.GetUtcNow()), (scan.Source, scan.FirstPassCompleted, scan.LastPassCompletedAt));
        Assert.Empty(await RecordsAsync(harness));
        // State categories still come from the REST states list.
        Assert.NotEmpty(await ReadAsync(harness, db => db.WorkItemStateCategories.ToListAsync(TestContext.Current.CancellationToken)));
        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal((CollectorRun.Succeeded, 6), (run.Outcome, run.ItemCount));
    }

    [Theory]
    [InlineData("notAvailable")]
    [InlineData("notPermitted")]
    [InlineData(null)]
    public async Task Without_analytics_auto_uses_the_scan(string? status)
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("NoAnalytics", null, status is null ? [] : [Analytics(status)]);
        var server = TwoTypes(harness);
        harness.Clients.Serve("NoAnalytics", server.Handler);

        await harness.TickAsync();

        Assert.Empty(server.ODataQueries);
        Assert.NotEmpty(server.Queries);
        Assert.Equal("wiql", (await ScanAsync(harness)).Source);
        Assert.Equal(6, (await CountsAsync(harness)).Sum(c => c.Count));
    }

    [Fact]
    public async Task The_setting_forces_either_source_whatever_the_probe_found()
    {
        await using (var forcedScan = await StartAsync(source: "Wiql"))
        {
            await forcedScan.AddProfileAsync("Forced", null, Analytics("available"));
            var server = TwoTypes(forcedScan);
            forcedScan.Clients.Serve("Forced", server.Handler);

            await forcedScan.TickAsync();

            Assert.Empty(server.ODataQueries);
            Assert.Equal("wiql", (await ScanAsync(forcedScan)).Source);
        }

        await using var forcedAnalytics = await StartAsync(source: "Analytics");
        await forcedAnalytics.AddProfileAsync("Forced", null, Analytics("notAvailable"));
        var second = TwoTypes(forcedAnalytics);
        forcedAnalytics.Clients.Serve("Forced", second.Handler);

        await forcedAnalytics.TickAsync();

        Assert.Single(second.ODataQueries);
        Assert.Equal("analytics", (await ScanAsync(forcedAnalytics)).Source);
    }

    [Fact]
    public async Task Moving_to_analytics_drops_the_scans_rows_and_moving_back_starts_a_fresh_pass()
    {
        await using var harness = await StartAsync();
        var profile = await harness.AddProfileAsync("Switch");
        var server = TwoTypes(harness);
        harness.Clients.Serve("Switch", server.Handler);
        await harness.TickAsync();
        Assert.Equal(6, (await RecordsAsync(harness)).Count);
        Assert.True((await ScanAsync(harness)).FirstPassCompleted);

        await harness.SetProbeAreasAsync(profile.Id, Analytics("available"));
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();

        Assert.Empty(await RecordsAsync(harness));
        Assert.Equal("analytics", (await ScanAsync(harness)).Source);
        Assert.Equal(6, (await CountsAsync(harness)).Sum(c => c.Count));

        await harness.SetProbeAreasAsync(profile.Id, Analytics("notAvailable"));
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        var before = await ScanAsync(harness);
        await harness.TickAsync();

        var after = await ScanAsync(harness);
        Assert.Equal("wiql", after.Source);
        Assert.NotEqual(before.PassId, after.PassId);
        Assert.Equal(harness.Clock.GetUtcNow(), after.PassStartedAt);
        // The fresh pass read everything again, so the project is counted by the scan.
        Assert.Equal(6, (await RecordsAsync(harness)).Count);
        Assert.Equal(6, (await CountsAsync(harness)).Sum(c => c.Count));
    }

    [Fact]
    public async Task Moving_back_to_the_scan_shows_the_project_as_counting_until_the_fresh_pass_completes()
    {
        await using var harness = await StartAsync(maxPerRun: 200);
        var profile = await harness.AddProfileAsync("Back", null, Analytics("available"));
        var server = new Server();
        server.Add(1, 450, harness.Clock.GetUtcNow().AddDays(-3));
        harness.Clients.Serve("Back", server.Handler);
        await harness.TickAsync();
        Assert.True((await ScanAsync(harness)).FirstPassCompleted);

        await harness.SetProbeAreasAsync(profile.Id, Analytics("notAvailable"));
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();

        // 450 items at 200 a run: the fresh pass is not done, so the counts are partial.
        var scan = await ScanAsync(harness);
        Assert.Equal(("wiql", false, (DateTimeOffset?)null), (scan.Source, scan.FirstPassCompleted, scan.LastPassCompletedAt));
        Assert.Equal(200, scan.PassScanned);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "Analytics refused the query (400): VS403670: The query is not valid.")]
    [InlineData(HttpStatusCode.Forbidden, "The account may not read this in Azure DevOps (403).")]
    public async Task An_analytics_error_fails_the_run_with_its_message(HttpStatusCode status, string message)
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Refused", null, Analytics("available"));
        var server = TwoTypes(harness);
        server.ODataStatus = status;
        harness.Clients.Serve("Refused", server.Handler);

        await harness.TickAsync();

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal(CollectorRun.Failed, run.Outcome);
        Assert.Contains(message, run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_source_setting_defaults_to_auto_and_must_be_known()
    {
        var options = new CollectorOptions();
        Assert.Equal("Auto", options.Jobs.WorkItems.Source);

        options.Jobs.WorkItems.Source = "Odata";
        var result = new CollectorOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("Collector:Jobs:WorkItems:Source", result.FailureMessage, StringComparison.Ordinal);
    }
}
