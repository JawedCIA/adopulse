namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// Advances the engine in real time: every second it applies the steps that have come due.
/// The timer comes from <see cref="TimeProvider"/>, so tests control it like the clock.
/// </summary>
public sealed class SimulationTicker(SimulationEngine engine, TimeProvider time) : IHostedService, IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private ITimer? _timer;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _timer = time.CreateTimer(_ => engine.CatchUp(), state: null, Interval, Interval);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Dispose();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
    }
}
