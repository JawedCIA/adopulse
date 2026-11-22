using System.Globalization;
using AdoPulse.MockAdo.Protocol;
using AdoPulse.MockAdo.Rest;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Routes;

/// <summary>Environments - List and Environment Deployment Records - List (F-067, api-version 7.0), project scope.</summary>
public static class EnvironmentRoutes
{
    /// <summary>The service owner the mock reports on every record (a fixed value; an open question).</summary>
    public static readonly Guid ServiceOwner = Guid.Parse("00025394-6065-48ca-87d9-7f5672854ef7");

    public static RouteGroupBuilder MapEnvironmentRoutes(this RouteGroupBuilder projectApis)
    {
        ArgumentNullException.ThrowIfNull(projectApis);

        projectApis.MapGet("/distributedtask/environments", (string collection, HttpContext context, SimulationEngine engine) =>
        {
            var (state, target, project, baseUrl) = Scope(context, collection, engine);
            var creator = GitRoutes.Identity(1, baseUrl, collection);
            var environments = EnvironmentCatalog.Environments(target).Where(environment => environment.Project.Id == project.Id)
                .Select(environment => new EnvironmentInstance(environment.Id, environment.Name, $"The {environment.Name} environment.", creator,
                    state.StartTime - PullRequestCatalog.History, creator, state.StartTime - PullRequestCatalog.History,
                    new EnvironmentProject(project.Id, project.Name), []))
                .ToList();
            return ListResult.Page(context, environments);
        });

        projectApis.MapGet("/distributedtask/environments/{environmentId}/environmentdeploymentrecords",
            (string collection, string environmentId, HttpContext context, SimulationEngine engine) =>
            {
                var (state, target, project, _) = Scope(context, collection, engine);
                var environment = int.TryParse(environmentId, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                    ? EnvironmentCatalog.Environments(target).FirstOrDefault(candidate => candidate.Id == id && candidate.Project.Id == project.Id)
                    : null;
                if (environment is null)
                {
                    return AdoErrors.EnvironmentNotFound(environmentId);
                }
                var records = EnvironmentCatalog.Deployments(state, target, environment)
                    .Select(deployment =>
                    {
                        var definition = new TaskOrchestrationOwner(deployment.Definition?.Id ?? 0, deployment.Definition?.Name ?? "Deploy");
                        var owner = new TaskOrchestrationOwner(deployment.Run,
                            string.Create(CultureInfo.InvariantCulture, $"{deployment.Finished:yyyyMMdd}.{deployment.Run}"));
                        return new EnvironmentDeploymentExecutionRecord(deployment.Id, environment.Id, definition, owner, "Build",
                            new Guid((int)(deployment.Id & 0x7fffffff), (short)environment.Id, 0, [0, 0, 0, 0, 0, 0, 0, 1]), project.Id, ServiceOwner,
                            string.Create(CultureInfo.InvariantCulture, $"Deploy_{environment.Name}_{deployment.Run}"), $"Deploy to {environment.Name}", 1,
                            "Deploy", 1, deployment.Result, deployment.Queued, deployment.Started, deployment.Finished);
                    })
                    .ToList();
                // This operation pages with top, not $top (Learn).
                return ListResult.Page(context, records, topName: "top");
            });

        return projectApis;
    }

    private static (SimulationState State, CollectionState Collection, ProjectState Project, string BaseUrl) Scope(
        HttpContext context, string collection, SimulationEngine engine)
    {
        var state = engine.Current;
        var target = state.Collections.First(candidate => string.Equals(candidate.Name, collection, StringComparison.OrdinalIgnoreCase));
        var request = context.Request;
        return (state, target, (ProjectState)context.Items[ProjectFilter.ItemKey]!, $"{request.Scheme}://{request.Host}{request.PathBase}");
    }
}
