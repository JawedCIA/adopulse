using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Simulation;

public sealed class BuildTimelineTests
{
    private static readonly DateTimeOffset _queued = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _started = _queued.AddMinutes(2);
    private static readonly TimeSpan _duration = TimeSpan.FromMinutes(10);

    private static BuildState Queued(JobOutcome planned = JobOutcome.Succeeded, int id = 7) => new(
        id, $"20260302.{id}", Guid.NewGuid(), DefinitionId: 3, "Platform CI", PoolId: 1,
        PlanId: Guid.NewGuid(), JobId: Guid.NewGuid(), _queued, _duration, planned);

    private static BuildState Running(JobOutcome planned = JobOutcome.Succeeded) =>
        Queued(planned) with { StartTime = _started, AgentName = "windows-agent-01" };

    private static BuildState Finished(JobOutcome planned, JobOutcome? outcome = null, DateTimeOffset? finish = null) =>
        Running(planned) with { FinishTime = finish ?? _started + _duration, Outcome = outcome ?? planned };

    private static List<TimelineEntry> Tasks(IEnumerable<TimelineEntry> records) =>
        [.. records.Where(record => record.Type == BuildTimeline.TaskType)];

    private static TimelineEntry Single(IEnumerable<TimelineEntry> records, string type) =>
        Assert.Single(records, record => record.Type == type);

    [Fact]
    public void Timeline_has_stage_phase_job_and_task_records_linked_by_parent()
    {
        var build = Running();

        var records = BuildTimeline.Records(build, _started.AddMinutes(1));

        var stage = Single(records, "Stage");
        var phase = Single(records, "Phase");
        var job = Single(records, "Job");
        Assert.Null(stage.ParentId);
        Assert.Equal(stage.Id, phase.ParentId);
        Assert.Equal(phase.Id, job.ParentId);
        Assert.Equal(build.JobId, job.Id);
        var tasks = Tasks(records);
        Assert.Equal(BuildTimeline.TaskNames, tasks.Select(task => task.Name));
        Assert.All(tasks, task => Assert.Equal(job.Id, task.ParentId));
        Assert.Equal(Enumerable.Range(1, tasks.Count), tasks.Select(task => task.Order));
        Assert.Equal(records.Count, records.Select(record => record.Id).Distinct().Count());
    }

    [Fact]
    public void Not_started_build_has_only_pending_records_without_times()
    {
        var records = BuildTimeline.Records(Queued(), _queued.AddMinutes(1));

        Assert.All(records, record =>
        {
            Assert.Equal(TimelineState.Pending, record.State);
            Assert.Null(record.Result);
            Assert.Null(record.StartTime);
            Assert.Null(record.FinishTime);
            Assert.Null(record.WorkerName);
        });
    }

    [Fact]
    public void Running_build_shows_finished_current_and_pending_tasks()
    {
        var now = _started + _duration / 2;

        var records = BuildTimeline.Records(Running(), now);

        foreach (var type in new[] { "Stage", "Phase", "Job" })
        {
            var parent = Single(records, type);
            Assert.Equal(TimelineState.InProgress, parent.State);
            Assert.Equal(_started, parent.StartTime);
            Assert.Null(parent.FinishTime);
            Assert.Null(parent.Result);
        }
        Assert.Equal("windows-agent-01", Single(records, "Job").WorkerName);
        var tasks = Tasks(records);
        var current = Assert.Single(tasks, task => task.State == TimelineState.InProgress);
        Assert.True(current.StartTime <= now);
        Assert.Null(current.FinishTime);
        Assert.Null(current.Result);
        var index = tasks.IndexOf(current);
        Assert.All(tasks.Take(index), task =>
        {
            Assert.Equal(TimelineState.Completed, task.State);
            Assert.Equal(TimelineResult.Succeeded, task.Result);
            Assert.True(task.FinishTime <= now);
        });
        Assert.All(tasks.Skip(index + 1), task =>
        {
            Assert.Equal(TimelineState.Pending, task.State);
            Assert.Null(task.StartTime);
        });
        Assert.Equal(_started, tasks[0].StartTime);
    }

    [Fact]
    public void Succeeded_build_completes_every_record_and_tasks_fill_the_run_time()
    {
        var build = Finished(JobOutcome.Succeeded);

        var records = BuildTimeline.Records(build, build.FinishTime!.Value.AddHours(1));

        Assert.All(records, record =>
        {
            Assert.Equal(TimelineState.Completed, record.State);
            Assert.Equal(TimelineResult.Succeeded, record.Result);
            Assert.NotNull(record.StartTime);
            Assert.NotNull(record.FinishTime);
        });
        var tasks = Tasks(records);
        Assert.Equal(build.StartTime, tasks[0].StartTime);
        Assert.Equal(build.FinishTime, tasks[^1].FinishTime);
        for (var i = 1; i < tasks.Count; i++)
        {
            Assert.Equal(tasks[i - 1].FinishTime, tasks[i].StartTime);
            Assert.True(tasks[i].StartTime < tasks[i].FinishTime);
        }
        var job = Single(records, "Job");
        Assert.Equal(build.StartTime, job.StartTime);
        Assert.Equal(build.FinishTime, job.FinishTime);
    }

    [Theory]
    [InlineData(JobOutcome.Failed, TimelineResult.Failed)]
    [InlineData(JobOutcome.Canceled, TimelineResult.Canceled)]
    public void Failed_or_canceled_build_stops_at_a_middle_task_and_skips_the_rest(JobOutcome outcome, TimelineResult expected)
    {
        var build = Finished(outcome);

        var records = BuildTimeline.Records(build, build.FinishTime!.Value);

        var tasks = Tasks(records);
        var stopped = Assert.Single(tasks, task => task.Result == expected);
        var index = tasks.IndexOf(stopped);
        Assert.InRange(index, 2, 5);
        Assert.Equal(build.FinishTime, stopped.FinishTime);
        Assert.Equal(expected == TimelineResult.Failed ? 1 : 0, stopped.ErrorCount);
        Assert.All(tasks.Take(index), task => Assert.Equal(TimelineResult.Succeeded, task.Result));
        Assert.All(tasks.Skip(index + 1), task =>
        {
            Assert.Equal(TimelineState.Completed, task.State);
            Assert.Equal(TimelineResult.Skipped, task.Result);
            Assert.Null(task.StartTime);
            Assert.Null(task.FinishTime);
        });
        Assert.Equal(expected, Single(records, "Job").Result);
        Assert.Equal(expected, Single(records, "Stage").Result);
    }

    [Fact]
    public void Partially_succeeded_build_has_one_middle_task_with_a_warning()
    {
        var build = Finished(JobOutcome.SucceededWithIssues);

        var records = BuildTimeline.Records(build, build.FinishTime!.Value);

        var tasks = Tasks(records);
        var warned = Assert.Single(tasks, task => task.Result == TimelineResult.SucceededWithIssues);
        Assert.InRange(tasks.IndexOf(warned), 2, 5);
        Assert.Equal(1, warned.WarningCount);
        Assert.All(tasks.Where(task => task != warned), task => Assert.Equal(TimelineResult.Succeeded, task.Result));
        Assert.Equal(TimelineResult.SucceededWithIssues, Single(records, "Job").Result);
    }

    [Fact]
    public void Abandoned_build_abandons_the_running_task_and_skips_the_rest()
    {
        var abandonedAt = _started + _duration / 2;
        var build = Finished(JobOutcome.Succeeded, JobOutcome.Abandoned, abandonedAt);

        var records = BuildTimeline.Records(build, abandonedAt.AddHours(1));

        var tasks = Tasks(records);
        var abandoned = Assert.Single(tasks, task => task.Result == TimelineResult.Abandoned);
        var index = tasks.IndexOf(abandoned);
        Assert.True(abandoned.StartTime < abandonedAt);
        Assert.Equal(abandonedAt, abandoned.FinishTime);
        Assert.All(tasks.Take(index), task => Assert.True(task.Result == TimelineResult.Succeeded && task.FinishTime < abandonedAt));
        Assert.All(tasks.Skip(index + 1), task => Assert.Equal(TimelineResult.Skipped, task.Result));
        var job = Single(records, "Job");
        Assert.Equal(TimelineResult.Abandoned, job.Result);
        Assert.Equal(abandonedAt, job.FinishTime);
    }

    [Fact]
    public void Running_view_matches_the_finished_timeline()
    {
        var running = Running(JobOutcome.Failed);
        var finished = running with { FinishTime = _started + _duration, Outcome = JobOutcome.Failed };

        var final = Tasks(BuildTimeline.Records(finished, finished.FinishTime!.Value));
        var midway = Tasks(BuildTimeline.Records(running, _started + _duration * 0.6));

        Assert.All(midway.Where(task => task.State == TimelineState.Completed),
            task => Assert.Equal(final.Single(other => other.Id == task.Id), task));
        Assert.Equal(final.Select(task => task.Id), midway.Select(task => task.Id));
    }

    [Fact]
    public void Timeline_is_the_same_on_every_read()
    {
        var build = Finished(JobOutcome.Failed);

        var first = BuildTimeline.Records(build, build.FinishTime!.Value);
        var second = BuildTimeline.Records(build, build.FinishTime!.Value.AddDays(1));

        Assert.Equal(first, second);
    }

    // F-085: the tasks a pipeline uses.

    private static readonly string[] _middleSteps = ["Restore", "Build", "Test", "Publish artifacts"];

    private static Dictionary<string, TaskRef?> TaskRefs(int definitionId, string definitionName)
    {
        var build = Finished(JobOutcome.Succeeded) with { DefinitionId = definitionId, DefinitionName = definitionName };
        return Tasks(BuildTimeline.Records(build, build.FinishTime!.Value)).ToDictionary(task => task.Name, task => task.Task);
    }

    [Fact]
    public void Task_records_carry_a_task_reference_and_the_job_steps_do_not()
    {
        var tasks = TaskRefs(3, "Platform CI");

        Assert.Null(tasks["Initialize job"]);
        Assert.Null(tasks["Finalize Job"]);
        Assert.Equal("Checkout", tasks["Checkout"]!.Name);
        Assert.All(_middleSteps, name => Assert.NotNull(tasks[name]));
        // A .NET pipeline that runs tests.
        Assert.Equal(["NuGetCommand", "DotNetCoreCLI", "VSTest", "PublishBuildArtifacts"],
            _middleSteps.Select(name => tasks[name]!.Name));
        Assert.Equal("2", tasks["Build"]!.Version.Split('.')[0]);
    }

    [Fact]
    public void Pending_and_skipped_tasks_carry_their_reference_too()
    {
        var pending = Tasks(BuildTimeline.Records(Queued(), _queued));
        var failed = Finished(JobOutcome.Failed);
        var skipped = Tasks(BuildTimeline.Records(failed, failed.FinishTime!.Value))
            .Where(task => task.Result == TimelineResult.Skipped && task.Name != "Finalize Job");

        Assert.NotNull(pending.Single(task => task.Name == "Build").Task);
        Assert.All(skipped, task => Assert.NotNull(task.Task));
    }

    [Fact]
    public void A_pipeline_always_uses_the_same_tasks_and_kinds_and_families_differ()
    {
        Assert.Equal(TaskRefs(7, "Web CI"), TaskRefs(7, "Web CI"));
        // Families by definition id: .NET, Node, Java.
        Assert.Equal("Npm", TaskRefs(4, "Web CI")["Restore"]!.Name);
        Assert.Equal("Maven", TaskRefs(5, "Web CI")["Restore"]!.Name);
        // A pipeline that runs no tests runs a script in its Test step; Docs pipelines build with PowerShell.
        Assert.Equal("CmdLine", TaskRefs(3, "Platform Docs")["Test"]!.Name);
        Assert.Equal("PowerShell", TaskRefs(3, "Platform Docs")["Build"]!.Name);
        Assert.Equal("PublishTestResults", TaskRefs(5, "Web Nightly 2")["Test"]!.Name);
    }

    [Fact]
    public void Some_pipelines_use_an_older_major_version_with_the_same_task_id()
    {
        var current = TaskRefs(3, "Platform CI")["Build"]!;
        var older = TaskRefs(12, "Platform CI")["Build"]!;

        Assert.Equal(("DotNetCoreCLI", current.Id), (older.Name, older.Id));
        Assert.Equal(("2", "1"), (current.Version.Split('.')[0], older.Version.Split('.')[0]));
        Assert.All(TaskCatalog.All, task => Assert.Matches(@"^\d+\.\d+\.\d+$", task.Version));
        Assert.Equal(TaskCatalog.All.Select(task => task.Name).Distinct().Count(), TaskCatalog.All.Select(task => task.Id).Distinct().Count());
    }
}
