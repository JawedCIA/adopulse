using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Simulation;

public sealed class ConcurrencyTests
{
    [Fact]
    public async Task Readers_never_see_a_partially_applied_step()
    {
        var clock = new ManualTimeProvider();
        var engine = new SimulationEngine(clock, [new RandomAgentToggleStep()]);
        engine.Load(TestScenarios.Valid());
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var violations = 0;
        var reads = 0;
        // The writer starts only once every reader is reading: on a busy machine the writer could otherwise finish
        // all its steps before a reader is scheduled, and the test would check nothing.
        const int readerCount = 4;
        using var readersStarted = new CountdownEvent(readerCount);

        var readers = Enumerable.Range(0, readerCount).Select(_ => Task.Run(() =>
        {
            var signalled = false;
            while (!stop.IsCancellationRequested)
            {
                var state = engine.Current;
                var stepTime = state.StartTime + (state.StepDuration * state.Step);
                var agents = state.Collections.SelectMany(c => c.Pools).SelectMany(p => p.Agents);
                if (state.Now != stepTime || (state.Step > 0 && agents.Any(agent => agent.StatusChangedOn != state.Now)))
                {
                    Interlocked.Increment(ref violations);
                }
                Interlocked.Increment(ref reads);
                if (!signalled)
                {
                    signalled = true;
                    readersStarted.Signal();
                }
            }
        }, TestContext.Current.CancellationToken)).ToArray();

        var writer = Task.Run(() =>
        {
            readersStarted.Wait(TestContext.Current.CancellationToken);
            for (var i = 0; i < 2_000; i++)
            {
                engine.Advance(TimeSpan.FromSeconds(5));
            }
        }, TestContext.Current.CancellationToken);

        await writer;
        await stop.CancelAsync();
        await Task.WhenAll(readers);

        Assert.Equal(0, violations);
        Assert.True(reads > 0);
        Assert.Equal(2_000, engine.Current.Step);
    }

    [Fact]
    public async Task Concurrent_advances_are_serialized()
    {
        var engine = new SimulationEngine(new ManualTimeProvider(), [new RandomAgentToggleStep()]);
        engine.Load(TestScenarios.Valid());

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 100; i++)
            {
                engine.Advance(TimeSpan.FromSeconds(5));
            }
        }, TestContext.Current.CancellationToken)));

        Assert.Equal(800, engine.Current.Step);
    }
}
