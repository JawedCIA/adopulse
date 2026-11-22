using System.Diagnostics;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Simulation;

/// <summary>
/// Tests that measure the mock's own speed run alone, after the others: run beside the whole suite, the machine's
/// load, not the mock, decided whether they finished in time.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RunsAlone
{
    public const string Name = "Timing";
}

[Collection(RunsAlone.Name)]
public sealed class TimingTests
{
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
}
