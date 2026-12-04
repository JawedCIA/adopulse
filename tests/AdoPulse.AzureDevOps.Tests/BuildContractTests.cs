using AdoPulse.AzureDevOps.Dtos;
using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>F-032: builds and timelines read with the client's own DTOs from the real mock.</summary>
public sealed class BuildContractTests(MockAdoServer mock) : IClassFixture<MockAdoServer>
{
    private static readonly string[] _results = ["succeeded", "partiallySucceeded", "failed", "canceled"];
    private static readonly string[] _states = ["pending", "inProgress", "completed"];

    private static async Task<string> FirstProjectAsync(AdoClient client) =>
        (await client.GetProjectsAsync(MockAdoServer.Collection, 100, TestContext.Current.CancellationToken)
            .FirstAsync(TestContext.Current.CancellationToken)).Name!;

    [Fact]
    public async Task Completed_builds_are_read_in_finish_order_from_a_minimum_time()
    {
        using var client = AdoClient.Create(mock.Connection());
        var project = await FirstProjectAsync(client);
        var since = DateTimeOffset.UtcNow.AddDays(-30);

        var builds = await client.GetBuildsAsync(
                MockAdoServer.Collection, project, BuildStatus.Completed, since, 100, TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        Assert.NotEmpty(builds);
        Assert.All(builds, build =>
        {
            Assert.True(build.Id > 0);
            Assert.Equal("completed", build.Status);
            Assert.Contains(build.Result, _results);
            Assert.NotNull(build.FinishTime);
            Assert.True(build.FinishTime >= since);
            Assert.NotNull(build.StartTime);
            Assert.True(build.Definition?.Id > 0);
            Assert.False(string.IsNullOrEmpty(build.Definition?.Name));
            Assert.Equal(project, build.Project?.Name);
            Assert.False(string.IsNullOrEmpty(build.BuildNumber));
        });
        Assert.Equal(builds.Select(build => build.FinishTime).Order(), builds.Select(build => build.FinishTime));
    }

    [Fact]
    public async Task Running_builds_have_no_result_and_their_timelines_have_linked_stages()
    {
        using var client = AdoClient.Create(mock.Connection());
        var projects = await client.GetProjectsAsync(MockAdoServer.Collection, 100, TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);
        var running = new List<(string Project, Build Build)>();
        // Jobs arrive as simulated time passes: move it on until some builds are running.
        for (var attempt = 0; attempt < 24 && running.Count == 0; attempt++)
        {
            await mock.AdvanceAsync(TimeSpan.FromMinutes(5));
            foreach (var project in projects)
            {
                await foreach (var build in client.GetBuildsAsync(
                    MockAdoServer.Collection, project.Name!, BuildStatus.InProgress, null, 100, TestContext.Current.CancellationToken))
                {
                    running.Add((project.Name!, build));
                }
            }
        }

        Assert.NotEmpty(running);
        Assert.All(running, item =>
        {
            Assert.Equal("inProgress", item.Build.Status);
            Assert.Null(item.Build.Result);
            Assert.Null(item.Build.FinishTime);
        });

        var (name, first) = running[0];
        var timeline = await client.GetTimelineAsync(MockAdoServer.Collection, name, first.Id, TestContext.Current.CancellationToken);

        Assert.NotNull(timeline);
        var records = timeline.Records ?? [];
        var stages = records.Where(record => record.Type == "Stage").ToList();
        Assert.NotEmpty(stages);
        Assert.All(records, record => Assert.Contains(record.State, _states));
        Assert.All(stages, stage => Assert.False(string.IsNullOrEmpty(stage.Name)));
        // Every record but the stages hangs under another record of the same timeline.
        var ids = records.Select(record => record.Id).ToHashSet();
        Assert.All(records.Where(record => record.Type != "Stage"), record => Assert.Contains(record.ParentId!.Value, ids));
    }

    [Fact]
    public async Task A_failed_builds_timeline_names_its_failed_task_with_an_error_issue()
    {
        using var client = AdoClient.Create(mock.Connection());
        var projects = await client.GetProjectsAsync(MockAdoServer.Collection, 100, TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);
        (string Project, Build Build)? failed = null;
        foreach (var project in projects)
        {
            failed ??= await client.GetBuildsAsync(
                    MockAdoServer.Collection, project.Name!, BuildStatus.Completed, DateTimeOffset.UtcNow.AddDays(-30), 100, TestContext.Current.CancellationToken)
                .Where(build => build.Result == "failed")
                .Select(build => ((string, Build)?)(project.Name!, build))
                .FirstOrDefaultAsync(TestContext.Current.CancellationToken);
        }
        Assert.NotNull(failed);

        var timeline = await client.GetTimelineAsync(MockAdoServer.Collection, failed.Value.Project, failed.Value.Build.Id, TestContext.Current.CancellationToken);

        var records = timeline.Records ?? [];
        var task = Assert.Single(records, record => record.Type == "Task" && record.Result is "failed" or "abandoned");
        if (task.Result == "failed")
        {
            Assert.Equal(1, task.ErrorCount);
            var issue = Assert.Single(task.Issues ?? []);
            Assert.Equal("error", issue.Type);
            Assert.False(string.IsNullOrEmpty(issue.Message));
        }
        Assert.All(records, record => Assert.True(record.WarningCount is null or >= 0));
    }

    [Fact]
    public async Task Task_records_carry_the_task_reference_they_run()
    {
        using var client = AdoClient.Create(mock.Connection());
        var projects = await client.GetProjectsAsync(MockAdoServer.Collection, 100, TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);
        var project = projects[0].Name!;
        var build = await client.GetBuildsAsync(
                MockAdoServer.Collection, project, BuildStatus.Completed, DateTimeOffset.UtcNow.AddDays(-30), 100, TestContext.Current.CancellationToken)
            .FirstAsync(TestContext.Current.CancellationToken);

        var timeline = await client.GetTimelineAsync(MockAdoServer.Collection, project, build.Id, TestContext.Current.CancellationToken);

        var tasks = (timeline.Records ?? []).Where(record => record.Type == "Task").ToList();
        var referenced = tasks.Where(record => record.Task is not null).ToList();
        Assert.NotEmpty(referenced);
        Assert.Contains(tasks, record => record.Task is null);
        Assert.All(referenced, record =>
        {
            Assert.NotEqual(Guid.Empty, record.Task!.Id);
            Assert.False(string.IsNullOrEmpty(record.Task.Name));
            Assert.Matches(@"^\d+\.", record.Task.Version);
        });
    }
}
