using System.Diagnostics;
using System.Text.Json.Nodes;
using AdoPulse.MockAdo.Rest;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Simulation;

public sealed class BuildStepTests
{
    private static SimulationEngine Engine(Action<JsonNode>? change = null)
    {
        var engine = new SimulationEngine(new ManualTimeProvider(), [new AgentJobStep(), new BuildStep()]);
        engine.Load(ScenarioLoader.Parse(TestScenarios.With(change ?? (_ => { }))));
        return engine;
    }

    private static Action<JsonNode> Busy(int buildsPerHour, int agents = 40, double offlinePerHour = 0) => scenario =>
    {
        var collection = scenario["collections"]![0]!;
        collection["buildsPerHour"] = buildsPerHour;
        collection["agentOfflineChancePerHour"] = offlinePerHour;
        collection["pools"]![0]!["agents"] = agents;
        collection["pools"]![1]!["agents"] = agents;
    };

    private static IEnumerable<(JobRequestState Job, PoolState Pool)> Jobs(SimulationState state) =>
        state.Collections[0].Pools.SelectMany(pool => pool.Jobs.Select(job => (job, pool)));

    [Fact]
    public void Every_finished_job_becomes_one_completed_build_with_the_same_values()
    {
        var engine = Engine(Busy(120));
        var finished = new Dictionary<int, BuildState>();

        for (var chunk = 0; chunk < 36; chunk++)
        {
            engine.Advance(TimeSpan.FromMinutes(10));
            foreach (var (job, pool) in Jobs(engine.Current).Where(item => item.Job.FinishTime is not null))
            {
                finished[job.BuildId] = BuildState.FromJob(job, pool);
            }
        }

        var completed = engine.Current.Collections[0].CompletedBuilds;
        Assert.True(finished.Count > 2 * AgentJobStep.FinishedJobsKeptPerPool, "Pools must have trimmed finished jobs.");
        Assert.Equal(finished.Keys.Order(), completed.Keys);
        Assert.All(finished.Values, build => Assert.Equal(build, completed[build.Id]));
        Assert.All(completed.Values, build => Assert.NotNull(build.AgentName));
    }

    [Fact]
    public void Builds_move_through_not_started_in_progress_and_completed()
    {
        var engine = Engine(Busy(240, agents: 1));
        var seen = new Dictionary<int, List<BuildState>>();

        for (var step = 0; step < 12 * 60 * 3; step++)
        {
            engine.Advance(TimeSpan.FromSeconds(5));
            foreach (var build in BuildCatalog.All(engine.Current.Collections[0]))
            {
                var history = seen.TryGetValue(build.Id, out var list) ? list : seen[build.Id] = [];
                if (history.Count == 0 || history[^1] != build)
                {
                    history.Add(build);
                }
            }
        }

        var lifecycles = seen.Values.Where(history => history[^1].Status == BuildStatus.Completed && history[0].Status == BuildStatus.NotStarted).ToList();
        Assert.NotEmpty(lifecycles);
        Assert.All(lifecycles, history =>
        {
            Assert.Equal([BuildStatus.NotStarted, BuildStatus.InProgress, BuildStatus.Completed], history.Select(build => build.Status));
            var (queued, running, completed) = (history[0], history[1], history[2]);
            Assert.True(queued is { StartTime: null, FinishTime: null, Outcome: null, AgentName: null });
            Assert.True(running is { StartTime: not null, FinishTime: null, Outcome: null, AgentName: not null });
            Assert.True(completed is { StartTime: not null, FinishTime: not null, Outcome: not null });
            Assert.Equal(running.StartTime, completed.StartTime);
            Assert.True(queued.QueueTime <= running.StartTime && running.StartTime < completed.FinishTime);
        });
    }

    [Fact]
    public void Build_results_follow_the_outcome_rates()
    {
        var engine = Engine(Busy(400));

        engine.Advance(TimeSpan.FromHours(30));

        var results = engine.Current.Collections[0].CompletedBuilds.Values.Select(BuildMapper.ResultName).ToList();
        Assert.True(results.Count > 10_000, $"Only {results.Count} builds completed.");
        AssertShare(results, "succeeded", 0.8);
        AssertShare(results, "partiallySucceeded", 0.05);
        AssertShare(results, "failed", 0.12);
        AssertShare(results, "canceled", 0.03);
    }

    [Fact]
    public void An_abandoned_job_fails_its_build()
    {
        var engine = Engine(Busy(240, agents: 4, offlinePerHour: 0.5));

        engine.Advance(TimeSpan.FromHours(6));

        var abandoned = engine.Current.Collections[0].CompletedBuilds.Values.Where(build => build.Outcome == JobOutcome.Abandoned).ToList();
        Assert.NotEmpty(abandoned);
        Assert.All(abandoned, build =>
        {
            Assert.Equal("failed", BuildMapper.ResultName(build));
            Assert.True(build.FinishTime < build.StartTime + build.Duration);
        });
    }

    [Fact]
    public void Historical_builds_finish_before_the_start_and_take_the_lowest_ids()
    {
        var engine = Engine(scenario =>
        {
            scenario["collections"]![0]!["historicalBuilds"] = 300;
            scenario["collections"]![0]!["buildsPerHour"] = 60;
        });
        var state = engine.Current;
        var collection = state.Collections[0];

        var history = collection.CompletedBuilds.Values.ToList();

        Assert.Equal(Enumerable.Range(1, 300), history.Select(build => build.Id));
        Assert.Equal(301, state.NextBuildId);
        Assert.All(history, build =>
        {
            Assert.Equal(BuildStatus.Completed, build.Status);
            Assert.True(build.QueueTime <= build.StartTime && build.FinishTime == build.StartTime + build.Duration);
            Assert.True(build.FinishTime <= state.StartTime);
            Assert.Equal(build.PlannedOutcome, build.Outcome);
            var definition = collection.Definitions.Single(candidate => candidate.Id == build.DefinitionId);
            Assert.Equal((definition.Name, definition.ProjectId, definition.PoolId), (build.DefinitionName, build.ProjectId, build.PoolId));
            Assert.Contains(build.AgentName, collection.Pools.Single(pool => pool.Id == build.PoolId).Agents.Select(agent => agent.Name));
            Assert.EndsWith($".{build.Id}", build.BuildNumber, StringComparison.Ordinal);
        });
        Assert.Equal(history.OrderBy(build => build.QueueTime).Select(build => build.Id), history.Select(build => build.Id));
        Assert.InRange((state.StartTime - history[0].QueueTime).TotalHours, 5, 5.5);

        engine.Advance(TimeSpan.FromHours(1));

        Assert.All(Jobs(engine.Current), item => Assert.True(item.Job.BuildId > 300));
    }

    [Fact]
    public void Historical_results_follow_the_outcome_rates()
    {
        var engine = Engine(scenario => scenario["collections"]![0]!["historicalBuilds"] = 20_000);

        var results = engine.Current.Collections[0].CompletedBuilds.Values.Select(BuildMapper.ResultName).ToList();

        Assert.Equal(20_000, results.Count);
        AssertShare(results, "succeeded", 0.8);
        AssertShare(results, "partiallySucceeded", 0.05);
        AssertShare(results, "failed", 0.12);
        AssertShare(results, "canceled", 0.03);
    }

    [Fact]
    public void History_does_not_change_the_live_simulation()
    {
        var without = Engine();
        var with = Engine(scenario => scenario["collections"]![0]!["historicalBuilds"] = 500);

        without.Advance(TimeSpan.FromHours(3));
        with.Advance(TimeSpan.FromHours(3));

        static object Shape(JobRequestState job, int offset) =>
            (job.RequestId, job.BuildId - offset, job.QueueTime, job.AssignTime, job.FinishTime, job.Result, job.AgentId);
        Assert.NotEmpty(Jobs(without.Current));
        Assert.Equal(Jobs(without.Current).Select(item => Shape(item.Job, 0)), Jobs(with.Current).Select(item => Shape(item.Job, 500)));
    }

    [Fact]
    public void Same_seed_gives_the_same_builds_and_timelines()
    {
        static List<object> Snapshot(SimulationEngine engine) =>
        [
            .. BuildCatalog.All(engine.Current.Collections[0]).SelectMany(build =>
                BuildTimeline.Records(build, engine.Current.Now).Cast<object>().Prepend(build)),
        ];
        var first = Engine(scenario => scenario["collections"]![0]!["historicalBuilds"] = 50);
        var second = Engine(scenario => scenario["collections"]![0]!["historicalBuilds"] = 50);

        first.Advance(TimeSpan.FromHours(4));
        second.Advance(TimeSpan.FromHours(4));

        Assert.Equal(Snapshot(first), Snapshot(second));
    }

    [Fact]
    public void Large_scenario_with_builds_loads_and_advances_a_full_week_within_60_seconds()
    {
        var engine = new SimulationEngine(new ManualTimeProvider(), [new AgentJobStep(), new BuildStep()]);
        var timer = Stopwatch.StartNew();

        engine.Load(ScenarioCatalog.Load("large"));
        var loaded = timer.Elapsed;
        engine.Advance(TimeSpan.FromDays(7));

        timer.Stop();
        Assert.Equal(50_000, engine.Current.Collections[0].CompletedBuilds.Count(build => build.Key <= 50_000));
        Assert.True(engine.Current.Collections[0].CompletedBuilds.Count > 100_000);
        Assert.True(loaded < TimeSpan.FromSeconds(5), $"Loading took {loaded.TotalSeconds:F1} s.");
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(60), $"Loading and a one-week advance took {timer.Elapsed.TotalSeconds:F1} s.");
    }

    private static void AssertShare(List<string?> results, string result, double expected)
    {
        var share = results.Count(candidate => candidate == result) / (double)results.Count;
        Assert.InRange(share, expected - 0.015, expected + 0.015);
    }
}
