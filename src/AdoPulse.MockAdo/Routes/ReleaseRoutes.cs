using System.Globalization;
using AdoPulse.MockAdo.Protocol;
using AdoPulse.MockAdo.Rest;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Routes;

/// <summary>
/// Classic Release (F-067, api-version 7.0), project scope: Definitions - List (stages with $expand=Environments) and
/// Deployments - List (minStartedTime, maxStartedTime, queryOrder, $top, definitionId; deploymentStatus,
/// operationStatus, minModifiedTime, and maxModifiedTime since F-088). Learn does not say how the
/// next continuation token is returned, so the mock sends none and ignores the parameter.
/// </summary>
public static class ReleaseRoutes
{
    public const int DefaultTop = 50;

    // Source: Microsoft Learn, Deployments - List, api-version 7.0, DeploymentStatus and DeploymentOperationStatus.
    private static readonly string[] _deploymentStatuses = ["undefined", "notDeployed", "inProgress", "succeeded", "partiallySucceeded", "failed", "all"];

    private static readonly string[] _operationStatuses =
    [
        "undefined", "queued", "scheduled", "pending", "approved", "rejected", "deferred", "queuedForAgent", "phaseInProgress", "phaseSucceeded",
        "phasePartiallySucceeded", "phaseFailed", "canceled", "phaseCanceled", "manualInterventionPending", "queuedForPipeline", "cancelling",
        "evaluatingGates", "gateFailed", "all",
    ];

    public static RouteGroupBuilder MapReleaseRoutes(this RouteGroupBuilder projectApis)
    {
        ArgumentNullException.ThrowIfNull(projectApis);

        projectApis.MapGet("/release/definitions", (string collection, HttpContext context, SimulationEngine engine) =>
        {
            var (state, target, project, baseUrl) = Scope(context, collection, engine);
            var expand = context.Request.Query["$expand"].ToString();
            var stages = expand.Split(',').Any(part => part.Trim().Equals("environments", StringComparison.OrdinalIgnoreCase));
            var creator = GitRoutes.Identity(1, baseUrl, collection);
            var created = state.StartTime - PullRequestCatalog.History;
            var definitions = ReleaseCatalog.Pipelines(target).Where(pipeline => pipeline.Project.Id == project.Id)
                .Select(pipeline => new ReleaseDefinition(pipeline.Id, pipeline.Name, "\\", DefinitionUrl(baseUrl, collection, project, pipeline), 1,
                    created, creator, created, creator, new ReleaseProjectReference(project.Id, project.Name),
                    stages ? [.. pipeline.Stages.Select(stage => new ReleaseDefinitionEnvironment(stage.Id, stage.Name, stage.Rank))] : null))
                .ToList();
            return Results.Json(new ListEnvelope<ReleaseDefinition>(definitions.Count, definitions));
        });

        projectApis.MapGet("/release/deployments", (string collection, HttpContext context, SimulationEngine engine) =>
        {
            var (state, target, project, baseUrl) = Scope(context, collection, engine);
            var query = context.Request.Query;
            if (!Time(query["minStartedTime"], out var min) || !Time(query["maxStartedTime"], out var max)
                || !Time(query["minModifiedTime"], out var minModified) || !Time(query["maxModifiedTime"], out var maxModified))
            {
                return AdoErrors.InvalidParameter("minStartedTime, maxStartedTime, minModifiedTime, and maxModifiedTime must be dates.");
            }
            var deploymentStatus = query["deploymentStatus"].ToString();
            var operationStatus = query["operationStatus"].ToString();
            if ((deploymentStatus.Length > 0 && !_deploymentStatuses.Contains(deploymentStatus, StringComparer.OrdinalIgnoreCase))
                || (operationStatus.Length > 0 && !_operationStatuses.Contains(operationStatus, StringComparer.OrdinalIgnoreCase)))
            {
                return AdoErrors.InvalidParameter("deploymentStatus or operationStatus is not a known value.");
            }
            var order = query["queryOrder"].ToString();
            if (order.Length > 0 && !order.Equals("ascending", StringComparison.OrdinalIgnoreCase) && !order.Equals("descending", StringComparison.OrdinalIgnoreCase))
            {
                return AdoErrors.InvalidParameter($"queryOrder '{order}' is not ascending or descending.");
            }
            var top = DefaultTop;
            if (query["$top"].Count > 0 && (!int.TryParse(query["$top"], NumberStyles.None, CultureInfo.InvariantCulture, out top) || top < 1))
            {
                return AdoErrors.InvalidParameter("$top must be a positive number.");
            }
            int? definitionId = int.TryParse(query["definitionId"], NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

            var requester = GitRoutes.Identity(2, baseUrl, collection);
            var selected = ReleaseCatalog.Pipelines(target)
                .Where(pipeline => pipeline.Project.Id == project.Id && (definitionId is null || pipeline.Id == definitionId))
                .SelectMany(pipeline => ReleaseCatalog.Deployments(state, pipeline))
                // A start-time filter leaves out deployments that have not started.
                .Where(deployment => (min is null && max is null) || deployment.Started is not null)
                .Where(deployment => min is null || deployment.Started >= min)
                .Where(deployment => max is null || deployment.Started <= max)
                .Where(deployment => Matches(deploymentStatus, deployment.Status) && Matches(operationStatus, deployment.OperationStatus))
                // lastModifiedOn is the latest of the deployment's times; both bounds are included (not documented).
                .Where(deployment => minModified is null || Modified(deployment) >= minModified)
                .Where(deployment => maxModified is null || Modified(deployment) <= maxModified);
            // Descending (newest first) unless ascending is asked for; the default order is not documented.
            var ordered = order.Equals("ascending", StringComparison.OrdinalIgnoreCase)
                ? selected.OrderBy(deployment => deployment.Started ?? deployment.Queued).ThenBy(deployment => deployment.Id)
                : selected.OrderByDescending(deployment => deployment.Started ?? deployment.Queued).ThenByDescending(deployment => deployment.Id);
            var page = ordered.Take(top).Select(deployment =>
                {
                    var pipeline = deployment.Pipeline;
                    var definition = new ReleaseDefinitionShallowReference(pipeline.Id, pipeline.Name, "\\", DefinitionUrl(baseUrl, collection, project, pipeline),
                        new ReleaseProjectReference(project.Id, project.Name));
                    return new ReleaseDeployment(deployment.Id,
                        new ReleaseReference(deployment.ReleaseId, $"Release-{deployment.Number}", deployment.Queued, requester, definition),
                        definition,
                        new ReleaseEnvironmentShallowReference(deployment.Id, deployment.Stage.Name,
                            $"{baseUrl}/{collection}/{project.Id}/_apis/Release/releases/{deployment.ReleaseId}/environments/{deployment.Id}"),
                        deployment.Stage.Id, 1, "automated", deployment.Status, deployment.OperationStatus, requester, requester, deployment.Queued,
                        deployment.Started, deployment.Completed, Modified(deployment), requester,
                        new ReleaseProjectReference(project.Id, project.Name));
                })
                .ToList();
            return Results.Json(new ListEnvelope<ReleaseDeployment>(page.Count, page));
        });

        return projectApis;
    }

    /// <summary>An empty filter, all, or undefined keeps every deployment; otherwise the value must match, ignoring case.</summary>
    private static bool Matches(string filter, string value) =>
        filter.Length == 0 || filter.Equals("all", StringComparison.OrdinalIgnoreCase) || filter.Equals("undefined", StringComparison.OrdinalIgnoreCase)
        || filter.Equals(value, StringComparison.OrdinalIgnoreCase);

    private static DateTimeOffset Modified(ReleaseDeploymentPlan deployment) => deployment.Completed ?? deployment.Started ?? deployment.Queued;

    private static bool Time(Microsoft.Extensions.Primitives.StringValues value, out DateTimeOffset? time)
    {
        time = null;
        if (value.Count == 0 || string.IsNullOrEmpty(value[0]))
        {
            return true;
        }
        if (DateTimeOffset.TryParse(value[0], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            time = parsed;
            return true;
        }
        return false;
    }

    private static string DefinitionUrl(string baseUrl, string collection, ProjectState project, ReleasePipelineState pipeline) =>
        $"{baseUrl}/{collection}/{project.Id}/_apis/Release/definitions/{pipeline.Id}";

    private static (SimulationState State, CollectionState Collection, ProjectState Project, string BaseUrl) Scope(
        HttpContext context, string collection, SimulationEngine engine)
    {
        var state = engine.Current;
        var target = state.Collections.First(candidate => string.Equals(candidate.Name, collection, StringComparison.OrdinalIgnoreCase));
        var request = context.Request;
        return (state, target, (ProjectState)context.Items[ProjectFilter.ItemKey]!, $"{request.Scheme}://{request.Host}{request.PathBase}");
    }
}
