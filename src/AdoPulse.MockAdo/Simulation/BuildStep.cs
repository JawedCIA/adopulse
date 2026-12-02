namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// Keeps every completed build. Runs after <see cref="AgentJobStep"/>: a job that finished during this step
/// becomes a completed build in the collection it came from (the pools are the server's, F-081), so the build
/// outlives the job request, which pools trim. Queued and running builds are read straight from the pools' jobs,
/// so this step only ever adds. It draws nothing from the random source.
/// </summary>
public sealed class BuildStep : ISimulationStep
{
    public SimulationState Apply(SimulationState state, SimulationRandom random)
    {
        ArgumentNullException.ThrowIfNull(state);

        // A job finishing in this step has a finish time after the previous step's time: AgentJobStep finishes
        // every due job on each step, and an abandoned job finishes at the step's own time.
        var stepStart = state.Now - state.StepDuration;
        var finished = state.Pools
            .SelectMany(pool => pool.Jobs.Where(job => job.FinishTime > stepStart).Select(job => (Job: job, Pool: pool)))
            .ToLookup(pair => pair.Job.Collection, StringComparer.Ordinal);
        if (finished.Count == 0)
        {
            return state;
        }

        var changed = false;
        var collections = state.Collections.Select(collection =>
        {
            var completed = collection.CompletedBuilds;
            foreach (var (job, pool) in finished[collection.Name])
            {
                if (!completed.ContainsKey(job.BuildId))
                {
                    completed = completed.Add(job.BuildId, BuildState.FromJob(job, pool));
                }
            }
            if (completed == collection.CompletedBuilds)
            {
                return collection;
            }
            changed = true;
            return collection with { CompletedBuilds = completed };
        }).ToArray();

        return changed ? state with { Collections = [.. collections] } : state;
    }
}
