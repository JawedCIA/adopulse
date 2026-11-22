using AdoPulse.MockAdo.Protocol;

namespace AdoPulse.MockAdo.Routes;

/// <summary>
/// The ADO REST surface. Requests pass, in order: authentication (fallback policy), the collection
/// check (then the project check for project routes), route matching, then the api-version check. That order is an open question in docs/MOCK-ADO.md.
/// </summary>
public static class AdoRoutes
{
    public static IEndpointRouteBuilder MapAdoRoutes(this IEndpointRouteBuilder app)
    {
        var collectionScope = app.MapGroup("/{collection}/_apis").AddEndpointFilter<CollectionFilter>();
        var projectScope = app.MapGroup("/{collection}/{project}/_apis")
            .AddEndpointFilter<CollectionFilter>()
            .AddEndpointFilter<ProjectFilter>();

        collectionScope.MapGroup("")
            .AddEndpointFilter<ApiVersionFilter>()
            .MapProjectRoutes()
            .MapIdentityRoutes()
            .MapDistributedTaskRoutes();

        projectScope.MapGroup("")
            .AddEndpointFilter<ApiVersionFilter>()
            .MapBuildRoutes()
            .MapTestRoutes()
            .MapGitRoutes()
            .MapEnvironmentRoutes()
            .MapReleaseRoutes();
        // Work items (F-014): WIQL is served at collection and project scope, the rest at collection scope.
        collectionScope.MapGroup("").AddEndpointFilter<ApiVersionFilter>().MapWorkItemRoutes();
        projectScope.MapGroup("").AddEndpointFilter<ApiVersionFilter>().MapWorkItemProjectRoutes();

        // Analytics OData (F-044): the version is part of the path, so no api-version check.
        app.MapGroup("/{collection}/{project}/_odata/{version}")
            .AddEndpointFilter<CollectionFilter>()
            .AddEndpointFilter<ProjectFilter>()
            .MapAnalyticsRoutes();

        // Anything else under _apis is an unknown route. Catch-alls have the lowest routing precedence.
        collectionScope.Map("/{**rest}", AdoErrors.RouteNotFound);
        projectScope.Map("/{**rest}", AdoErrors.RouteNotFound);

        return app;
    }
}
