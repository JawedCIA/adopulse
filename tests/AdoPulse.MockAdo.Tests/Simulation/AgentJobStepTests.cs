using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Simulation;

public sealed class AgentJobStepTests
{
    private static readonly string[] _outcomeNames = ["succeeded", "partiallySucceeded", "failed", "canceled"];

    private static SimulationEngine Engine(Action<JsonNode>? change = null)
    {
        var engine = new SimulationEngine(new ManualTimeProvider(), [new AgentJobStep()]);
        engine.Load(ScenarioLoader.Parse(TestScenarios.With(change ?? (_ => { }))));
        return engine;
    }

    private static IEnumerable<JobRequestState> Jobs(SimulationState state) =>
        state.Collections.SelectMany(c => c.Pools).SelectMany(p => p.Jobs);

    private static IEnumerable<AgentState> Agents(SimulationState state) =>
        state.Collections.SelectMany(c => c.Pools).SelectMany(p => p.Agents);

    /// <summary>Applies one step directly, so a test can start from a hand-made state.</summary>
    private static SimulationState Tick(SimulationState state, SimulationRandom random) =>
        new AgentJobStep().Apply(state with { Now = state.Now + state.StepDuration, Step = state.Step + 1 }, random);

    [Fact]
    public void Generates_build_definitions_tied_to_pools()
    {
        var collection = Engine().Current.Collections[0];

        Assert.Equal(2 * 3, collection.Definitions.Length);
        Assert.All(collection.Definitions, definition =>
        {
            Assert.Contains(definition.PoolId, collection.Pools.Select(pool => pool.Id));
            Assert.Contains(definition.ProjectId, collection.Projects.Select(project => project.Id));
        });
        Assert.Equal(collection.Definitions.Length, collection.Definitions.Select(d => d.Id).Distinct().Count());
        Assert.All(collection.Pools, pool => Assert.Contains(collection.Definitions, definition => definition.PoolId == pool.Id));
    }

    [Fact]
    public void Jobs_arrive_at_the_scenario_rate()
    {
        var engine = Engine(s => s["collections"]![0]!["buildsPerHour"] = 60);

        engine.Advance(TimeSpan.FromHours(10));

        // 600 expected; a Poisson count stays within about 3 standard deviations (±75).
        var created = engine.Current.NextRequestId - 1;
        Assert.InRange(created, 525, 675);
    }

    [Fact]
    public void Queued_jobs_are_assigned_first_in_first_out()
    {
        var engine = Engine(s =>
        {
            s["collections"]![0]!["buildsPerHour"] = 120;
            s["collections"]![0]!["pools"]![0]!["agents"] = 1;
        });

        engine.Advance(TimeSpan.FromHours(3));

        foreach (var pool in engine.Current.Collections[0].Pools)
        {
            var started = pool.Jobs.Where(job => job.AssignTime is not null).OrderBy(job => job.AssignTime).ThenBy(job => job.RequestId).ToList();
            Assert.Equal(started.OrderBy(job => job.QueueTime).ThenBy(job => job.RequestId).Select(job => job.RequestId), started.Select(job => job.RequestId));
            Assert.Contains(pool.Jobs, job => job.AssignTime is null);
        }
    }

    [Fact]
    public void Jobs_only_run_on_an_agent_of_their_own_pool_one_at_a_time()
    {
        var engine = Engine(s => s["collections"]![0]!["buildsPerHour"] = 120);
        engine.Advance(TimeSpan.FromHours(2));

        foreach (var pool in engine.Current.Collections[0].Pools)
        {
            var running = pool.Jobs.Where(job => job.AssignTime is not null && job.FinishTime is null).ToList();
            Assert.All(running, job => Assert.Contains(job.AgentId, pool.Agents.Select(agent => (int?)agent.Id)));
            Assert.Equal(running.Count, running.Select(job => job.AgentId).Distinct().Count());
            Assert.All(pool.Agents.Where(agent => agent.AssignedRequestId is not null), agent =>
                Assert.Contains(agent.AssignedRequestId, running.Select(job => (long?)job.RequestId)));
        }
    }

    [Fact]
    public void Jobs_run_for_a_duration_in_the_scenario_range()
    {
        var engine = Engine(s => s["collections"]![0]!["jobMinutes"] = new JsonArray(4, 9));

        engine.Advance(TimeSpan.FromHours(4));

        var finished = Jobs(engine.Current).Where(job => job.Result is not null and not JobOutcome.Abandoned).ToList();
        Assert.NotEmpty(finished);
        Assert.All(finished, job => Assert.InRange((job.FinishTime!.Value - job.AssignTime!.Value).TotalMinutes, 4, 9));
    }

    [Theory]
    [InlineData("failed", JobOutcome.Failed)]
    [InlineData("partiallySucceeded", JobOutcome.SucceededWithIssues)]
    [InlineData("canceled", JobOutcome.Canceled)]
    [InlineData("succeeded", JobOutcome.Succeeded)]
    public void Results_follow_the_outcome_rates(string outcome, JobOutcome expected)
    {
        var engine = Engine(s =>
        {
            var outcomes = s["collections"]![0]!["outcomes"]!;
            foreach (var name in _outcomeNames)
            {
                outcomes[name] = name == outcome ? 1 : 0;
            }
            s["collections"]![0]!["agentOfflineChancePerHour"] = 0;
        });

        engine.Advance(TimeSpan.FromHours(4));

        var results = Jobs(engine.Current).Where(job => job.Result is not null).Select(job => job.Result).Distinct();
        Assert.Equal([expected], results);
    }

    [Fact]
    public void Agents_go_offline_and_come_back()
    {
        var engine = Engine(s => s["collections"]![0]!["agentOfflineChancePerHour"] = 0.5);
        var wentOffline = new HashSet<int>();
        var cameBack = new HashSet<int>();

        for (var i = 0; i < 6 * 12; i++)
        {
            engine.Advance(TimeSpan.FromMinutes(5));
            foreach (var agent in Agents(engine.Current))
            {
                if (agent.Status == AgentStatus.Offline)
                {
                    wentOffline.Add(agent.Id);
                }
                else if (wentOffline.Contains(agent.Id))
                {
                    cameBack.Add(agent.Id);
                }
            }
        }

        Assert.NotEmpty(wentOffline);
        Assert.NotEmpty(cameBack);
        Assert.All(Agents(engine.Current).Where(a => a.Status == AgentStatus.Offline), agent => Assert.Null(agent.AssignedRequestId));
    }

    [Fact]
    public void Agents_get_disabled_and_re_enabled()
    {
        var engine = Engine(s => s["collections"]![0]!["agentDisableChancePerHour"] = 0.5);
        var disabled = new HashSet<int>();
        var reEnabled = new HashSet<int>();

        for (var i = 0; i < 12 * 12; i++)
        {
            engine.Advance(TimeSpan.FromMinutes(5));
            foreach (var agent in Agents(engine.Current))
            {
                if (!agent.Enabled)
                {
                    disabled.Add(agent.Id);
                }
                else if (disabled.Contains(agent.Id))
                {
                    reEnabled.Add(agent.Id);
                }
            }
        }

        Assert.NotEmpty(disabled);
        Assert.NotEmpty(reEnabled);
    }

    [Fact]
    public void A_disabled_agent_finishes_its_job_but_takes_no_new_one()
    {
        var engine = Engine(s =>
        {
            s["collections"]![0]!["buildsPerHour"] = 600;
            s["collections"]![0]!["agentOfflineChancePerHour"] = 0;
            s["collections"]![0]!["pools"] = JsonNode.Parse("""[{ "name": "Solo", "agents": 1, "versions": ["3.248.0"] }]""");
        });
        engine.Advance(TimeSpan.FromMinutes(10));
        var state = engine.Current;
        var agent = state.Collections[0].Pools[0].Agents[0];
        Assert.NotNull(agent.AssignedRequestId);
        var runningJob = agent.AssignedRequestId!.Value;
        state = WithAgent(state, agent with { Enabled = false, DisabledUntil = state.Now.AddDays(1) });

        var random = new SimulationRandom(1);
        for (var i = 0; i < 12 * 60; i++)
        {
            state = Tick(state, random);
        }

        var pool = state.Collections[0].Pools[0];
        var finished = pool.Jobs.Single(job => job.RequestId == runningJob);
        Assert.NotNull(finished.FinishTime);
        Assert.NotEqual(JobOutcome.Abandoned, finished.Result);
        Assert.Null(pool.Agents[0].AssignedRequestId);
        Assert.DoesNotContain(pool.Jobs, job => job.AgentId == agent.Id && job.RequestId != runningJob && job.AssignTime > finished.AssignTime);
        Assert.Contains(pool.Jobs, job => job.AssignTime is null);
    }

    [Fact]
    public void An_agent_going_offline_mid_job_abandons_it()
    {
        // Jobs run ten hours, so the agent is certain to drop while its job is still running.
        var engine = Engine(s =>
        {
            s["collections"]![0]!["buildsPerHour"] = 600;
            s["collections"]![0]!["agentOfflineChancePerHour"] = 0;
            s["collections"]![0]!["jobMinutes"] = new JsonArray(600, 600);
        });
        engine.Advance(TimeSpan.FromMinutes(10));
        var busy = Agents(engine.Current).First(agent => agent.AssignedRequestId is not null);
        var requestId = busy.AssignedRequestId!.Value;
        var settings = engine.Current.Collections[0].Settings with { AgentOfflineChancePerHour = 1 };
        var state = engine.Current with { Collections = [engine.Current.Collections[0] with { Settings = settings }] };

        var random = new SimulationRandom(3);
        while (Agents(state).Single(a => a.Id == busy.Id).Status == AgentStatus.Online)
        {
            state = Tick(state, random);
        }

        var job = Jobs(state).Single(j => j.RequestId == requestId);
        var agentAfter = Agents(state).Single(a => a.Id == busy.Id);
        Assert.Equal(JobOutcome.Abandoned, job.Result);
        Assert.Equal(agentAfter.StatusChangedOn, job.FinishTime);
        Assert.Null(agentAfter.AssignedRequestId);
        Assert.Equal(requestId, agentAfter.LastCompletedRequest?.RequestId);
    }

    [Fact]
    public void Finished_jobs_are_trimmed_to_the_most_recent_per_pool()
    {
        var engine = Engine(s => s["collections"]![0]!["buildsPerHour"] = 400);

        engine.Advance(TimeSpan.FromHours(12));

        Assert.All(engine.Current.Collections[0].Pools, pool =>
            Assert.InRange(pool.Jobs.Count(job => job.FinishTime is not null), 1, AgentJobStep.FinishedJobsKeptPerPool));
    }

    [Fact]
    public void Same_seed_gives_the_same_jobs_and_agent_states()
    {
        var first = Engine();
        var second = Engine();

        first.Advance(TimeSpan.FromHours(6));
        second.Advance(TimeSpan.FromHours(3));
        second.Advance(TimeSpan.FromHours(3));

        Assert.Equal(JsonSerializer.Serialize(first.Current), JsonSerializer.Serialize(second.Current));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Large_scenario_advances_a_full_week_within_60_seconds()
    {
        var engine = new SimulationEngine(new ManualTimeProvider(), [new AgentJobStep()]);
        engine.Load(ScenarioCatalog.Load("large"));
        var timer = Stopwatch.StartNew();

        engine.Advance(TimeSpan.FromDays(7));

        timer.Stop();
        Assert.Equal(7 * 24 * 60 * 12, engine.Current.Step);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(60), $"A one-week advance took {timer.Elapsed.TotalSeconds:F1} s.");
    }

    private static SimulationState WithAgent(SimulationState state, AgentState agent) => state with
    {
        Collections = [.. state.Collections.Select(collection => collection with
        {
            Pools = [.. collection.Pools.Select(pool => pool with
            {
                Agents = [.. pool.Agents.Select(existing => existing.Id == agent.Id ? agent : existing)],
            })],
        })],
    };
}
