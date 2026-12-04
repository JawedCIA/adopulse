using System.Buffers.Binary;
using System.Collections.Immutable;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// A build's timeline, computed on request from the build and the snapshot's time, never stored, so it
/// cannot drift from the build. One Stage holds one Phase, which holds the build's one agent Job (id equal
/// to the job request's jobId), which holds the tasks. The layout (record ids, task lengths, which task
/// fails or warns) comes from a random sequence seeded by the plan id, so it is the same on every read.
/// Tasks share the job's run time by weight; a failed or canceled build stops at one of the middle tasks
/// and the tasks after it are skipped. A running build shows finished tasks, the current one, and pending ones.
/// </summary>
public static class BuildTimeline
{
    public const string StageType = "Stage";
    public const string PhaseType = "Phase";
    public const string JobType = "Job";
    public const string TaskType = "Task";

    /// <summary>Stage, phase, and job are all named Build, like the job request's jobName.</summary>
    public const string RecordName = "Build";

    public static readonly ImmutableArray<string> TaskNames =
        ["Initialize job", "Checkout", "Restore", "Build", "Test", "Publish artifacts", "Finalize Job"];

    private const long LayoutSalt = 0x7469_6D65; // "time"
    private const int FirstMiddleTask = 2;
    private const int MiddleTasks = 4;

    public static IReadOnlyList<TimelineEntry> Records(BuildState build, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(build);

        var layout = Layout.For(build);
        var parent = BuildRecordState(build);
        var records = new List<TimelineEntry>(3 + TaskNames.Length)
        {
            Parent(layout.StageId, null, StageType, parent, build),
            Parent(layout.PhaseId, layout.StageId, PhaseType, parent, build),
            Parent(build.JobId, layout.PhaseId, JobType, parent, build) with { WorkerName = Worker(build) },
        };
        for (var index = 0; index < TaskNames.Length; index++)
        {
            records.Add(Task(build, layout, index, now));
        }
        return records;
    }

    /// <summary>The index of the Test task in <see cref="TaskNames"/> (F-042).</summary>
    public const int TestTask = 4;

    /// <summary>
    /// Whether a completed build ran its Test task to an end (F-042), and whether the build failed there. A
    /// canceled or abandoned build, or one that failed before the Test task, ran no tests.
    /// </summary>
    public static (bool Ran, bool FailedThere) TestTaskOf(BuildState build)
    {
        ArgumentNullException.ThrowIfNull(build);
        if (build.FinishTime is null || build.Outcome is not (JobOutcome.Succeeded or JobOutcome.SucceededWithIssues or JobOutcome.Failed))
        {
            return (false, false);
        }
        var layout = Layout.For(build);
        return layout.LastTask < TestTask
            ? (false, false)
            : (true, layout.LastTask == TestTask && build.PlannedOutcome == JobOutcome.Failed);
    }

    /// <summary>A random sequence for one build, independent of the simulation's own sequence.</summary>
    internal static SimulationRandom RandomFor(BuildState build, long salt)
    {
        Span<byte> bytes = stackalloc byte[16];
        build.PlanId.TryWriteBytes(bytes);
        return new SimulationRandom(BinaryPrimitives.ReadInt64LittleEndian(bytes) ^ salt);
    }

    private static (TimelineState State, TimelineResult? Result, DateTimeOffset? Start, DateTimeOffset? Finish) BuildRecordState(
        BuildState build) => build.Status switch
        {
            BuildStatus.NotStarted => (TimelineState.Pending, null, null, null),
            BuildStatus.InProgress => (TimelineState.InProgress, null, build.StartTime, null),
            _ => (TimelineState.Completed, ResultOf(build.Outcome!.Value), build.StartTime, build.FinishTime),
        };

    private static TimelineEntry Parent(
        Guid id, Guid? parentId, string type,
        (TimelineState State, TimelineResult? Result, DateTimeOffset? Start, DateTimeOffset? Finish) state, BuildState build) =>
        new(id, parentId, type, RecordName, Order: 1, state.State, state.Result, state.Start, state.Finish,
            state.Finish ?? state.Start ?? build.QueueTime, WorkerName: null, ErrorCount: 0, WarningCount: 0);

    private static TimelineEntry Task(BuildState build, Layout layout, int index, DateTimeOffset now)
    {
        var entry = new TimelineEntry(layout.TaskIds[index], build.JobId, TaskType, TaskNames[index], index + 1,
            TimelineState.Pending, null, null, null, build.QueueTime, null, 0, 0,
            TaskCatalog.For(build.DefinitionId, build.DefinitionName)[index]);
        if (build.StartTime is not { } start)
        {
            return entry;
        }

        var finished = build.FinishTime is not null;
        if (index > layout.LastTask)
        {
            return finished ? entry with { State = TimelineState.Completed, Result = TimelineResult.Skipped } : entry;
        }

        var (taskStart, taskEnd) = layout.Span(index, start, build.Duration);
        var worker = Worker(build);
        if (build.Outcome == JobOutcome.Abandoned)
        {
            // The task running when the agent went away is abandoned; the ones after it never ran.
            var abandonedAt = build.FinishTime!.Value;
            var abandonedTask = layout.FirstTaskEndingAtOrAfter(abandonedAt, start, build.Duration);
            return index < abandonedTask ? Completed(entry, taskStart, taskEnd, layout.PlannedResult(index, build.PlannedOutcome), worker)
                : index == abandonedTask ? Completed(entry, taskStart, abandonedAt, TimelineResult.Abandoned, worker)
                : entry with { State = TimelineState.Completed, Result = TimelineResult.Skipped };
        }

        if (finished || taskEnd <= now)
        {
            return Completed(entry, taskStart, taskEnd, layout.PlannedResult(index, build.PlannedOutcome), worker);
        }
        return taskStart <= now
            ? entry with { State = TimelineState.InProgress, StartTime = taskStart, LastModified = taskStart, WorkerName = worker }
            : entry;
    }

    private static TimelineEntry Completed(
        TimelineEntry entry, DateTimeOffset start, DateTimeOffset finish, TimelineResult result, string? worker) => entry with
        {
            State = TimelineState.Completed,
            Result = result,
            StartTime = start,
            FinishTime = finish,
            LastModified = finish,
            WorkerName = worker,
            ErrorCount = result == TimelineResult.Failed ? 1 : 0,
            WarningCount = result == TimelineResult.SucceededWithIssues ? 1 : 0,
        };

    private static string? Worker(BuildState build) => build.StartTime is null ? null : build.AgentName;

    private static TimelineResult ResultOf(JobOutcome outcome) => outcome switch
    {
        JobOutcome.Succeeded => TimelineResult.Succeeded,
        JobOutcome.SucceededWithIssues => TimelineResult.SucceededWithIssues,
        JobOutcome.Failed => TimelineResult.Failed,
        JobOutcome.Canceled => TimelineResult.Canceled,
        _ => TimelineResult.Abandoned,
    };

    /// <summary>The fixed shape of one build's timeline.</summary>
    private sealed class Layout
    {
        public Guid StageId { get; private init; }

        public Guid PhaseId { get; private init; }

        public Guid[] TaskIds { get; private init; } = [];

        /// <summary>The last task that runs: a middle task for a failed or canceled build, else the final one.</summary>
        public int LastTask { get; private init; }

        private int[] Weights { get; init; } = [];

        private int WarningTask { get; init; }

        public static Layout For(BuildState build)
        {
            var random = RandomFor(build, LayoutSalt);
            var stageId = random.NextGuid();
            var phaseId = random.NextGuid();
            var taskIds = TaskNames.Select(_ => random.NextGuid()).ToArray();
            var weights = TaskNames.Select((_, index) => IsMiddle(index) ? 3 + random.Next(10) : index == 1 ? 2 : 1).ToArray();
            var stopTask = FirstMiddleTask + random.Next(MiddleTasks);
            var warningTask = FirstMiddleTask + random.Next(MiddleTasks);
            var stops = build.PlannedOutcome is JobOutcome.Failed or JobOutcome.Canceled;
            return new Layout
            {
                StageId = stageId,
                PhaseId = phaseId,
                TaskIds = taskIds,
                Weights = weights,
                LastTask = stops ? stopTask : TaskNames.Length - 1,
                WarningTask = build.PlannedOutcome == JobOutcome.SucceededWithIssues ? warningTask : -1,
            };
        }

        /// <summary>Planned start and end of a task: the tasks up to <see cref="LastTask"/> share the run time by weight.</summary>
        public (DateTimeOffset Start, DateTimeOffset End) Span(int index, DateTimeOffset start, TimeSpan duration)
        {
            long total = Weights.Take(LastTask + 1).Sum();
            long before = Weights.Take(index).Sum();
            var after = before + Weights[index];
            return (start + TimeSpan.FromTicks(duration.Ticks * before / total),
                index == LastTask ? start + duration : start + TimeSpan.FromTicks(duration.Ticks * after / total));
        }

        public int FirstTaskEndingAtOrAfter(DateTimeOffset moment, DateTimeOffset start, TimeSpan duration)
        {
            for (var index = 0; index < LastTask; index++)
            {
                if (Span(index, start, duration).End >= moment)
                {
                    return index;
                }
            }
            return LastTask;
        }

        public TimelineResult PlannedResult(int index, JobOutcome planned) =>
            index == LastTask && planned == JobOutcome.Failed ? TimelineResult.Failed
            : index == LastTask && planned == JobOutcome.Canceled ? TimelineResult.Canceled
            : index == WarningTask ? TimelineResult.SucceededWithIssues
            : TimelineResult.Succeeded;

        private static bool IsMiddle(int index) => index >= FirstMiddleTask && index < FirstMiddleTask + MiddleTasks;
    }
}
