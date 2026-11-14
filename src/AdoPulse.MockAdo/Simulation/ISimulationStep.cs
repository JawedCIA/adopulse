namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// One part of the simulation, applied once per step in registration order (F-012 adds agents
/// and jobs, F-013 builds). It must be a pure function of the state and the random source,
/// and must not read the clock: <see cref="SimulationState.Now"/> is the step's time.
/// </summary>
public interface ISimulationStep
{
    SimulationState Apply(SimulationState state, SimulationRandom random);
}
