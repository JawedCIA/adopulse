namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// Runs the simulation. Time comes only from the injected <see cref="TimeProvider"/> plus time added
/// through <see cref="Advance"/>, and the world moves in fixed steps, so the state depends only on
/// the scenario, its seed, the start time, and elapsed simulated time.
/// Writers are serialized by a lock; readers take <see cref="Current"/>, an immutable snapshot
/// replaced atomically after each step.
/// </summary>
public sealed class SimulationEngine(TimeProvider time, IEnumerable<ISimulationStep> steps)
{
    private readonly ISimulationStep[] _steps = [.. steps];
    private readonly Lock _gate = new();
    private ScenarioDefinition? _scenario;
    private SimulationRandom _random = new(0);
    private DateTimeOffset _loadedAt;
    private TimeSpan _advanced;
    private SimulationState? _current;

    /// <summary>The latest complete state. Safe to call from any thread.</summary>
    public SimulationState Current =>
        Volatile.Read(ref _current) ?? throw new InvalidOperationException("No scenario is loaded.");

    /// <summary>Loads a scenario and starts its world at the current time.</summary>
    public void Load(ScenarioDefinition scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        lock (_gate)
        {
            LoadLocked(scenario);
        }
    }

    /// <summary>Reloads the current scenario from its seed.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            LoadLocked(_scenario ?? throw new InvalidOperationException("No scenario is loaded."));
        }
    }

    /// <summary>Moves simulated time forward by <paramref name="duration"/> on top of real time.</summary>
    public void Advance(TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        lock (_gate)
        {
            _advanced += duration;
            CatchUpLocked();
        }
    }

    /// <summary>Applies every whole step that is due by now. Called by the background ticker.</summary>
    public void CatchUp()
    {
        lock (_gate)
        {
            CatchUpLocked();
        }
    }

    private void LoadLocked(ScenarioDefinition scenario)
    {
        _scenario = scenario;
        _random = new SimulationRandom(scenario.Seed);
        _loadedAt = time.GetUtcNow();
        _advanced = TimeSpan.Zero;
        Volatile.Write(ref _current, WorldGenerator.Generate(scenario, _loadedAt, _random));
    }

    private void CatchUpLocked()
    {
        var state = _current ?? throw new InvalidOperationException("No scenario is loaded.");
        var target = state.StartTime + (time.GetUtcNow() - _loadedAt) + _advanced;
        while (state.Now + state.StepDuration <= target)
        {
            state = ApplyStep(state);
            Volatile.Write(ref _current, state);
        }
    }

    private SimulationState ApplyStep(SimulationState state)
    {
        var next = state with { Now = state.Now + state.StepDuration, Step = state.Step + 1 };
        foreach (var step in _steps)
        {
            next = step.Apply(next, _random);
        }
        return next;
    }
}
