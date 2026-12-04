namespace AdoPulse.MockAdo.Simulation;

/// <summary>An environment of a project (F-067).</summary>
public sealed record EnvironmentState(int Id, string Name, ProjectState Project, int Position);

/// <summary>
/// One deployment to an environment (F-067). Result and Finished are null while it runs, and Started too while it
/// waits to start (F-088).
/// </summary>
public sealed record DeploymentPlan(
    long Id, EnvironmentState Environment, DefinitionState? Definition, int Run, string? Result, DateTimeOffset Queued, DateTimeOffset? Started,
    DateTimeOffset? Finished);

/// <summary>
/// Environments and their deployments (F-067), computed on request from the seed and the simulated time, never
/// stored. Each project gets the collection's <see cref="CollectionScenario.Environments"/> (Dev, Test, Production by
/// default); the first deploys about twice an hour, the second once, the third about every three hours, any later
/// one less, each by one of the project's pipelines, from <see cref="PullRequestCatalog.History"/> before the scenario
/// started. Results: about 85% succeeded, 5% succeeded with issues, 7% failed, 2% canceled, 1% skipped. The next one or
/// two may already be queued: such a deployment is listed without a result and finish time while it runs, and without
/// a start time too while it waits (F-088).
/// </summary>
public static class EnvironmentCatalog
{
    private static readonly double[] _rates = [2, 1, 0.3];
    private const long DeploymentSalt = 0x6465_706c; // "depl"

    public static IReadOnlyList<EnvironmentState> Environments(CollectionState collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        var names = collection.Settings.Environments;
        return [.. collection.Projects.SelectMany((project, projectIndex) =>
            names.Select((name, position) => new EnvironmentState(1 + (projectIndex * 100) + position, name, project, position)))];
    }

    /// <summary>The environment's deployments queued by the state's time, newest first.</summary>
    public static IReadOnlyList<DeploymentPlan> Deployments(SimulationState state, CollectionState collection, EnvironmentState environment)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(environment);
        var rate = environment.Position < _rates.Length ? _rates[environment.Position] : 0.2;
        var origin = state.StartTime - PullRequestCatalog.History;
        var count = (int)Math.Floor((state.Now - origin).TotalHours * rate);
        var definitions = collection.Definitions.Where(definition => definition.ProjectId == environment.Project.Id).ToList();
        var deployments = new List<DeploymentPlan>(count + 2);
        // Two more than may have finished: the next ones may already be queued or running.
        for (var number = count + 2; number >= 1; number--)
        {
            var random = new SimulationRandom(((long)state.Seed << 32) ^ (environment.Id * 7_919L) ^ (number * 2_654_435_761L) ^ DeploymentSalt);
            var finished = origin + TimeSpan.FromHours((number - 1 + random.NextDouble()) / rate);
            var started = finished - TimeSpan.FromMinutes(2 + random.Next(18));
            var queued = started - TimeSpan.FromMinutes(random.Next(5));
            var roll = random.NextDouble();
            var result = roll < 0.85 ? "succeeded" : roll < 0.90 ? "succeededWithIssues" : roll < 0.97 ? "failed" : roll < 0.99 ? "canceled" : "skipped";
            var definition = definitions.Count == 0 ? null : definitions[random.Next(definitions.Count)];
            if (queued > state.Now)
            {
                continue;
            }
            var done = finished <= state.Now;
            deployments.Add(new DeploymentPlan((environment.Id * 10_000_000L) + number, environment, definition, number, done ? result : null, queued,
                started <= state.Now ? started : null, done ? finished : null));
        }
        return deployments;
    }
}
