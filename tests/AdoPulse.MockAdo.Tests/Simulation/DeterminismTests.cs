using System.Text.Json;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Simulation;

public sealed class DeterminismTests
{
    private static SimulationEngine NewEngine(ManualTimeProvider clock, ScenarioDefinition scenario)
    {
        var engine = new SimulationEngine(clock, [new RandomAgentToggleStep()]);
        engine.Load(scenario);
        return engine;
    }

    private static string Snapshot(SimulationEngine engine) => JsonSerializer.Serialize(engine.Current);

    [Fact]
    public void Same_scenario_seed_and_start_give_identical_state()
    {
        var first = NewEngine(new ManualTimeProvider(), TestScenarios.Valid());
        var second = NewEngine(new ManualTimeProvider(), TestScenarios.Valid());

        first.Advance(TimeSpan.FromHours(2));
        second.Advance(TimeSpan.FromHours(2));

        Assert.Equal(Snapshot(first), Snapshot(second));
    }

    [Fact]
    public void Advancing_one_hour_at_once_equals_advancing_30_minutes_twice()
    {
        var once = NewEngine(new ManualTimeProvider(), TestScenarios.Valid());
        var twice = NewEngine(new ManualTimeProvider(), TestScenarios.Valid());

        once.Advance(TimeSpan.FromHours(1));
        twice.Advance(TimeSpan.FromMinutes(30));
        twice.Advance(TimeSpan.FromMinutes(30));

        Assert.Equal(Snapshot(once), Snapshot(twice));
    }

    [Fact]
    public void Real_time_and_advanced_time_produce_the_same_state()
    {
        var clock = new ManualTimeProvider();
        var realTime = NewEngine(clock, TestScenarios.Valid());
        var advanced = NewEngine(new ManualTimeProvider(), TestScenarios.Valid());

        clock.Advance(TimeSpan.FromMinutes(45));
        realTime.CatchUp();
        advanced.Advance(TimeSpan.FromMinutes(45));

        Assert.Equal(Snapshot(advanced), Snapshot(realTime));
    }

    [Fact]
    public void A_different_seed_gives_a_different_world()
    {
        var first = NewEngine(new ManualTimeProvider(), TestScenarios.Valid(seed: 1));
        var second = NewEngine(new ManualTimeProvider(), TestScenarios.Valid(seed: 2));

        Assert.NotEqual(Snapshot(first), Snapshot(second));
    }

    [Fact]
    public void State_advances_in_fixed_steps()
    {
        var engine = NewEngine(new ManualTimeProvider(), TestScenarios.Valid());

        engine.Advance(TimeSpan.FromSeconds(12));

        Assert.Equal(2, engine.Current.Step);
        Assert.Equal(ManualTimeProvider.DefaultStart.AddSeconds(10), engine.Current.Now);
    }

    [Fact]
    public void Time_does_not_move_unless_the_clock_or_an_advance_moves_it()
    {
        var engine = NewEngine(new ManualTimeProvider(), TestScenarios.Valid());

        engine.CatchUp();
        engine.CatchUp();

        Assert.Equal(0, engine.Current.Step);
        Assert.Equal(ManualTimeProvider.DefaultStart, engine.Current.Now);
    }

    [Fact]
    public void Reset_restores_the_initial_world()
    {
        var engine = NewEngine(new ManualTimeProvider(), TestScenarios.Valid());
        var initial = Snapshot(engine);
        engine.Advance(TimeSpan.FromHours(3));

        engine.Reset();

        Assert.Equal(initial, Snapshot(engine));
    }

    [Fact]
    public void Random_sequence_is_fixed_for_a_seed()
    {
        var random = new SimulationRandom(42);

        var values = Enumerable.Range(0, 3).Select(_ => random.Next(1000)).ToArray();

        // Pinned SplitMix64 output, computed independently. A change here changes every scenario's world.
        Assert.Equal([741, 159, 278], values);
    }
}
