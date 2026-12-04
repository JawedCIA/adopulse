namespace AdoPulse.MockAdo.Simulation;

/// <summary>A classic release pipeline (F-067): one per second project, its stages the collection's environments.</summary>
public sealed record ReleasePipelineState(int Id, string Name, ProjectState Project, int ProjectIndex, IReadOnlyList<ReleaseStageState> Stages);

/// <summary>A stage of a classic release pipeline (a release definition environment).</summary>
public sealed record ReleaseStageState(int Id, string Name, int Rank);

/// <summary>One deployment of a release to a stage. Started and Completed are null when it has not reached them.</summary>
public sealed record ReleaseDeploymentPlan(
    int Id, ReleasePipelineState Pipeline, ReleaseStageState Stage, int ReleaseId, int Number, string Status, string OperationStatus,
    DateTimeOffset Queued, DateTimeOffset? Started, DateTimeOffset? Completed);

/// <summary>
/// Classic release pipelines and their deployments (F-067), computed on request from the seed and the simulated
/// time, never stored. Projects at odd positions (the second, fourth, ...) have one release pipeline, "{project} Release",
/// whose stages are the collection's environments. The first stage deploys about every two hours, the second every
/// four, the third every ten, any later one less, from <see cref="PullRequestCatalog.History"/> before the scenario
/// started. Statuses: about 85% succeeded, 5% partiallySucceeded, 7% failed, and 3% notDeployed (rejected at approval,
/// never started); a deployment that has started but not finished is inProgress, and one queued but not started is
/// notDeployed with the operation status queued, pending, or queuedForAgent (F-088).
/// </summary>
public static class ReleaseCatalog
{
    private static readonly double[] _rates = [0.5, 0.25, 0.1];
    private const long ReleaseSalt = 0x7265_6c73; // "rels"

    /// <summary>The operation status of a deployment queued but not started (F-088): DeploymentOperationStatus values.</summary>
    private static readonly string[] _waiting = ["queued", "pending", "queuedForAgent"];

    public static IReadOnlyList<ReleasePipelineState> Pipelines(CollectionState collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        var names = collection.Settings.Environments;
        return [.. collection.Projects
            .Select((project, index) => (project, index))
            .Where(entry => entry.index % 2 == 1)
            .Select(entry => new ReleasePipelineState(1 + entry.index, $"{entry.project.Name} Release", entry.project, entry.index,
                [.. names.Select((name, position) => new ReleaseStageState(1000 + (entry.index * 100) + position, name, position + 1))]))];
    }

    /// <summary>Every deployment of the pipeline queued by the state's time, oldest first.</summary>
    public static IReadOnlyList<ReleaseDeploymentPlan> Deployments(SimulationState state, ReleasePipelineState pipeline)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(pipeline);
        var origin = state.StartTime - PullRequestCatalog.History;
        var hours = (state.Now - origin).TotalHours;
        var deployments = new List<ReleaseDeploymentPlan>();
        foreach (var stage in pipeline.Stages)
        {
            var rate = stage.Rank - 1 < _rates.Length ? _rates[stage.Rank - 1] : 0.05;
            // One more than have finished: the next one may already be queued or running.
            var count = (int)Math.Floor(hours * rate) + 1;
            for (var number = 1; number <= count; number++)
            {
                var random = new SimulationRandom(((long)state.Seed << 32) ^ (stage.Id * 7_919L) ^ (number * 2_654_435_761L) ^ ReleaseSalt);
                var completed = origin + TimeSpan.FromHours((number - 1 + random.NextDouble()) / rate);
                var started = completed - TimeSpan.FromMinutes(3 + random.Next(25));
                var queued = started - TimeSpan.FromMinutes(random.Next(10));
                if (queued > state.Now)
                {
                    continue;
                }
                var roll = random.NextDouble();
                // Drawn last so the earlier draws, and so every finished deployment, stay as they were before F-088.
                var waiting = _waiting[random.Next(_waiting.Length)];
                var (status, operation) = completed > state.Now
                    ? started <= state.Now ? ("inProgress", "phaseInProgress") : ("notDeployed", waiting)
                    : roll < 0.85 ? ("succeeded", "phaseSucceeded")
                    : roll < 0.90 ? ("partiallySucceeded", "phasePartiallySucceeded")
                    : roll < 0.97 ? ("failed", "phaseFailed")
                    : ("notDeployed", "rejected");
                var reached = status is not "notDeployed";
                deployments.Add(new ReleaseDeploymentPlan((stage.Id * 100_000) + number, pipeline, stage, (pipeline.Id * 100_000) + number, number,
                    status, operation, queued, reached ? started : null, status is "inProgress" || !reached ? null : completed));
            }
        }
        return [.. deployments.OrderBy(deployment => deployment.Started ?? deployment.Queued).ThenBy(deployment => deployment.Id)];
    }
}
