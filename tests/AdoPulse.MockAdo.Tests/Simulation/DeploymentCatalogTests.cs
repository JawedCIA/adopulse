using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Simulation;

/// <summary>
/// F-088: deployments not finished yet. Environment deployment records list a deployment that runs (no result, no
/// finish time) or waits to start (no start time either); classic release deployments queued but not started wait with
/// a DeploymentOperationStatus. Each test walks simulated time in five-minute steps over two days.
/// </summary>
public sealed class DeploymentCatalogTests
{
    private static readonly string[] _waiting = ["queued", "pending", "queuedForAgent"];

    private static SimulationState Start()
    {
        var engine = new SimulationEngine(new ManualTimeProvider(), []);
        engine.Load(ScenarioLoader.Parse(TestScenarios.With(_ => { })));
        return engine.Current;
    }

    private static IEnumerable<SimulationState> Times(SimulationState start) =>
        Enumerable.Range(0, 2 * 24 * 12).Select(step => start with { Now = start.Now.AddMinutes(5 * step) });

    [Fact]
    public void Environment_records_include_deployments_running_and_waiting_newest_first_and_never_from_the_future()
    {
        var start = Start();
        var collection = start.Collections[0];
        var environments = EnvironmentCatalog.Environments(collection).Take(6).ToList();
        var (running, waiting) = (0, 0);

        foreach (var state in Times(start))
        {
            foreach (var environment in environments)
            {
                var deployments = EnvironmentCatalog.Deployments(state, collection, environment);
                var unfinished = deployments.TakeWhile(deployment => deployment.Finished is null).ToList();
                Assert.All(deployments.Skip(unfinished.Count), deployment => Assert.NotNull(deployment.Finished));
                Assert.True(unfinished.Count <= 2, $"{unfinished.Count} unfinished at {state.Now:O}");
                Assert.All(deployments, deployment => Assert.True(deployment.Queued <= state.Now));
                foreach (var deployment in unfinished)
                {
                    Assert.Null(deployment.Result);
                    if (deployment.Started is { } started)
                    {
                        Assert.True(deployment.Queued <= started && started <= state.Now);
                        running++;
                    }
                    else
                    {
                        waiting++;
                    }
                }
            }
        }

        Assert.True(running > 0 && waiting > 0, $"running {running}, waiting {waiting}");
    }

    [Fact]
    public void A_finished_record_is_the_same_whenever_it_is_read()
    {
        var start = Start();
        var collection = start.Collections[0];
        var environment = EnvironmentCatalog.Environments(collection)[0];
        var later = start with { Now = start.Now.AddDays(2) };

        var before = EnvironmentCatalog.Deployments(start, collection, environment).Where(deployment => deployment.Finished is not null).ToList();
        var after = EnvironmentCatalog.Deployments(later, collection, environment).ToDictionary(deployment => deployment.Id);

        Assert.NotEmpty(before);
        Assert.All(before, deployment => Assert.Equal(deployment, after[deployment.Id]));
    }

    [Fact]
    public void Release_deployments_queued_but_not_started_wait_with_an_operation_status()
    {
        var start = Start();
        var pipeline = ReleaseCatalog.Pipelines(start.Collections[0])[0];
        var seen = new HashSet<string>();

        foreach (var state in Times(start))
        {
            foreach (var deployment in ReleaseCatalog.Deployments(state, pipeline).Where(deployment => deployment.Started is null && deployment.OperationStatus != "rejected"))
            {
                Assert.Equal("notDeployed", deployment.Status);
                Assert.Contains(deployment.OperationStatus, _waiting);
                Assert.True(deployment.Queued <= state.Now);
                seen.Add(deployment.OperationStatus);
            }
        }

        Assert.NotEmpty(seen);
    }
}
