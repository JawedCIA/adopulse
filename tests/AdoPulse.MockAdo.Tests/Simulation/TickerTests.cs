using AdoPulse.MockAdo.Simulation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AdoPulse.MockAdo.Tests.Simulation;

public sealed class TickerTests
{
    [Fact]
    public async Task Ticker_advances_the_engine_with_real_time()
    {
        var clock = new ManualTimeProvider();
        var engine = new SimulationEngine(clock, []);
        engine.Load(TestScenarios.Valid());
        using var ticker = new SimulationTicker(engine, clock);
        await ticker.StartAsync(TestContext.Current.CancellationToken);

        clock.Advance(TimeSpan.FromSeconds(10));
        clock.FireTimers();

        Assert.Equal(2, engine.Current.Step);
        await ticker.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Ticker_stops_its_timer_on_shutdown()
    {
        var clock = new ManualTimeProvider();
        var engine = new SimulationEngine(clock, []);
        engine.Load(TestScenarios.Valid());
        using var ticker = new SimulationTicker(engine, clock);
        await ticker.StartAsync(TestContext.Current.CancellationToken);

        await ticker.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, clock.ActiveTimers);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Mock_host_runs_the_ticker_and_loads_the_configured_scenario()
    {
        using var factory = new MockAdoFactory();

        Assert.Contains(factory.Services.GetServices<IHostedService>(), service => service is SimulationTicker);
        Assert.Equal("default", factory.Services.GetRequiredService<SimulationEngine>().Current.ScenarioName);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Mock_host_time_moves_only_when_a_test_advances_it()
    {
        using var factory = new MockAdoFactory();
        var engine = factory.Services.GetRequiredService<SimulationEngine>();

        factory.Clock.FireTimers();

        Assert.Equal(0, engine.Current.Step);
    }
}
